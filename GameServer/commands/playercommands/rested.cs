using System;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.Database;
using DOL.GS.Commands;

namespace DOL.GS.PlayerCommands
{
    [Cmd(
        "&rested",
        ePrivLevel.Player,
        "/rested",
        "Shows your current rested experience and related information.")]
    public class RestedCommandHandler : ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;
            var rested = player.RestedExperience;

            if (args.Length > 1 && args[1].Equals("reset", StringComparison.OrdinalIgnoreCase))
            {
                if ((ePrivLevel)client.Account.PrivLevel != ePrivLevel.Admin)
                {
                    player.Out.SendMessage("You do not have permission to reset rested buffer.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                rested.RestedBuffer = 0;
                GameServer.Database.SaveObject(rested);
                player.UpdateRestedEffect();
                player.Out.SendMessage("Rested buffer has been reset to 0.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return;
            }

            double percentage = RestedExperienceUtil.GetBufferPercentage(player);
            player.Out.SendMessage($"Rested Buffer: {percentage:F1}% remaining", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            if (RestedExperienceUtil.GetMaxRestedBuffer(player) > RestedExperienceUtil.MAX_RESTED_BUFFER)
                player.Out.SendMessage($"Your realm standing holds your pool at {(double) RestedExperienceUtil.GetMaxRestedBuffer(player) / RestedExperienceUtil.MAX_RESTED_BUFFER:0.#}x the usual size. It fills in {RestedExperienceUtil.GetHoursToFillBuffer(player) / 24:F0} days offline.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            if (rested.RestedBuffer > 0)
            {
                int estimateLevel = Math.Max((int)player.Level, RestedExperienceUtil.MINIMUM_XP_LEVEL);
                long xpPerKill = RestedExperienceUtil.GetXpForLevel(estimateLevel);
                long estXP = (long)(rested.RestedBuffer / ((double)RestedExperienceUtil.MAX_RESTED_BUFFER / (xpPerKill * 50)));
                long estRP = (long)(rested.RestedBuffer / ((double)RestedExperienceUtil.MAX_RESTED_BUFFER / (1000 * 5)));
                long estBP = (long)(rested.RestedBuffer / ((double)RestedExperienceUtil.MAX_RESTED_BUFFER / (100 * 50)));
                
                string breakdown = "This is worth approximately:";
                string xpLabel = player.Level < estimateLevel ? $"XP at level {estimateLevel}" : "XP";
                breakdown += $"\n  {xpLabel}: {estXP:N0}";
                breakdown += $"\n  RP: {estRP:N0}";
                breakdown += $"\n  BP: {estBP:N0}";
                player.Out.SendMessage(breakdown, eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            player.Out.SendMessage($"Last Logout: {(rested.LastLogoutTime == DateTime.MinValue ? "Never" : rested.LastLogoutTime.ToString("g"))}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
} 
