using DOL.GS.PacketHandler;
using DOL.GS.Scripts.discord;
using DOL.GS.ServerProperties;
using DOL.Language;
using System.Collections.Generic;

namespace DOL.GS.Commands
{
    [CmdAttribute(
         "&lfg",
         ePrivLevel.Player,
         "Broadcast a LFG message to other players in the same region",
         "/lfg <message>")]
    public class LFGCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private const string LFG_TIMEOUT_KEY = "lastLFGTick";

        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length < 2)
            {
                DisplayMessage(client, LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Broadcast.NoText"));
                return;
            }

            if (client.Player.IsMuted)
            {
                client.Player.Out.SendMessage("You have been muted. You cannot broadcast.", eChatType.CT_Staff, eChatLoc.CL_SystemWindow);
                return;
            }

            string message = string.Join(" ", args, 1, args.Length - 1);
            long lastLfgTick = client.Player.TempProperties.GetProperty<long>(LFG_TIMEOUT_KEY);
            int slowModeLength = Properties.LFG_SLOWMODE_LENGTH * 1000;

            if ((GameLoop.GameLoopTime - lastLfgTick) < slowModeLength && client.Account.PrivLevel == 1) // 60 secs
            {
                // Message: You must wait {0} seconds before using this command again.
                ChatUtil.SendSystemMessage(client, "PLCommands.LFG.List.Wait", Properties.LFG_SLOWMODE_LENGTH - (GameLoop.GameLoopTime - lastLfgTick) / 1000);
                return;
            }

            Broadcast(client.Player, message); 
        }

        private static void Broadcast(GamePlayer player, string message)
        {
            foreach (GamePlayer otherPlayer in ClientService.Instance.GetPlayersForRealmWideChatMessage(player))
            {
                // [BT] Skip if the receiving player has the sender on their ignore list
                if (otherPlayer.IgnoreList.Contains(player.Name))
                    continue;

                otherPlayer.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "Scripts.Players.LFG.Message", $"{player.Name} ({player.Level}, {player.CharacterClass.Name})", message), eChatType.CT_LookingForGroup, eChatLoc.CL_ChatWindow);
            }

            if (Properties.DISCORD_ACTIVE)
                WebhookMessage.LogChatMessage(player, eChatType.CT_LookingForGroup, message);

            if (player.Client.Account.PrivLevel == 1)
                player.Client.Player.TempProperties.SetProperty(LFG_TIMEOUT_KEY, GameLoop.GameLoopTime);
        } 

        /// <summary>
        /// Detects activity type from message keywords and player location.
        /// Maps keywords to specific activity types following Requirement 7.
        /// </summary>
        private static eLFGActivityType DetectActivityType(string message, GamePlayer player)
        {
            string messageLower = message.ToLower();

            // Keywords "thid", "thidranki", "battleground" OR player in Thidranki region → Thidranki
            if (messageLower.Contains("thid") ||
                messageLower.Contains("thidranki") ||
                messageLower.Contains("battleground") ||
                player.CurrentRegionID == 299)
            {
                return eLFGActivityType.Thidranki;
            }

            // Keywords "rvr", "pvp", "frontier", "keep", "siege", "relic" → RvR
            if (messageLower.Contains("rvr") ||
                messageLower.Contains("pvp") ||
                messageLower.Contains("frontier") ||
                messageLower.Contains("keep") ||
                messageLower.Contains("siege") ||
                messageLower.Contains("relic"))
            {
                return eLFGActivityType.RvR;
            }

            // Keywords "xp", "pve", "leveling", "exp", "level" → PvE Leveling
            if (messageLower.Contains("xp") ||
                messageLower.Contains("pve") ||
                messageLower.Contains("leveling") ||
                messageLower.Contains("exp") ||
                messageLower.Contains("level"))
            {
                return eLFGActivityType.PvELeveling;
            }

            // Keywords "dragon", "gol", "cuul", "gjal" → Dragon Raid
            if (messageLower.Contains("dragon") ||
                messageLower.Contains("gol") ||
                messageLower.Contains("cuul") ||
                messageLower.Contains("gjal"))
            {
                return eLFGActivityType.DragonRaid;
            }

            // Keywords "df", "darkness", "falls" → Darkness Falls
            if (messageLower.Contains("df") ||
                messageLower.Contains("darkness") ||
                messageLower.Contains("falls"))
            {
                return eLFGActivityType.DarknessFalls;
            }

            // Default if no keywords match → Any
            return eLFGActivityType.Any;
        }

        private static void EnrollInAutoGroup(GamePlayer player, string message)
        {
            eAutoGroupType groupType = eAutoGroupType.PvE; // Default to PvE
            string messageLower = message.ToLower();

            // Check if player is in Thidranki zone (region 299) or message contains 'thid'
            if (player.CurrentRegionID == 299 || messageLower.Contains("thid"))
            {
                groupType = eAutoGroupType.Thid;
            }
            // Check for RvR keywords
            else if (messageLower.Contains("rvr") || messageLower.Contains("pvp"))
            {
                groupType = eAutoGroupType.RvR;
            }
            // Check for PvE keywords (xp, pve, leveling)
            else if (messageLower.Contains("xp") || messageLower.Contains("pve") || messageLower.Contains("leveling"))
            {
                groupType = eAutoGroupType.PvE;
            }
            // Default is already PvE, so no else needed

            AutoGroupService.QueuePlayer(player, groupType);
        }
    }
}
