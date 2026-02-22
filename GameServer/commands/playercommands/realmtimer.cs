using DOL.GS.PacketHandler;
using DOL.GS.Utils;
using DOL.GS.ServerProperties;
using System;
using System.Collections.Generic;

namespace DOL.GS.Commands
{
    [CmdAttribute(
       "&realmtimer",
       ePrivLevel.Player,
         "Displays the players current realmtimer Status", "/realmtimer")]
    public class RealmTimerCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "realmtimer"))
                return;

            BTPlayer player = client.Player as BTPlayer;
            List<string> messageLines = new List<string>();
            bool isGM = client.Account.PrivLevel > 1;

            // Original PvP Realm Timer System
            if (Properties.PVP_REALM_TIMER_MINUTES > 0)
            {
                string realmname = "None";
                switch ((eRealm)RealmTimer.CurrentRealm(client.Player))
                {
                    case eRealm.Albion:
                        realmname = "Albion";
                        break;
                    case eRealm.Midgard:
                        realmname = "Midgard";
                        break;
                    case eRealm.Hibernia:
                        realmname = "Hibernia";
                        break;
                    default:
                        realmname = "None";
                        break;
                }

                TimeSpan realmtimerminutes = TimeSpan.FromMinutes(RealmTimer.TimeLeftOnTimer(client.Player));
                messageLines.Add("=== RvR Realm Timer ===");
                messageLines.Add($"Status Realm: {realmname}");
                messageLines.Add($"Time Left: {realmtimerminutes.Hours}h {realmtimerminutes.Minutes}m");
                messageLines.Add("");
            }

            if (Properties.REALM_SWITCHING_ENABLED && player != null)
            {
                string realm = "None";
                switch (player.Realm)
                {
                    case eRealm.Albion:
                        realm = "Albion";
                        break;
                    case eRealm.Midgard:
                        realm = "Midgard";
                        break;
                    case eRealm.Hibernia:
                        realm = "Hibernia";
                        break;
                    default:
                        realm = "None";
                        break;
                }
                 
                bool isInMainRealm = RealmSwitchingTimer.IsMainRealm(player);

                messageLines.Add("=== Realm Switching Status ===");
                messageLines.Add($"Current Realm: {realm}"); 
                messageLines.Add("");

                // Debug information - only show for privileged players
                if (isGM)
                {
                    messageLines.Add("=== Debug Information (GM Only) ===");
                    messageLines.Add($"DB Account.Realm_Timer_Realm: {player.Client.Account.Realm_Timer_Realm}");
                    messageLines.Add($"DB Account.Realm_Timer_Last_Combat: {player.Client.Account.Realm_Timer_Last_Combat}");
                    messageLines.Add($"Current eRealm enum value: {(int)player.Realm} ({player.Realm})");
                    messageLines.Add($"Player Privilege Level: {player.Client.Account.PrivLevel}");
                    messageLines.Add($"Current Zone ID: {player.CurrentZone?.ID}");
                    messageLines.Add($"Current Zone IsRvR: {player.CurrentZone?.IsRvR}");
                    messageLines.Add("");
                }

                double switchingTimeLeft = RealmSwitchingTimer.GetTimeLeftOnTimer(player);
                if (switchingTimeLeft > 0)
                {
                    TimeSpan switchingTimer = TimeSpan.FromMinutes(switchingTimeLeft);
                    messageLines.Add($"RvR Access Timer: {switchingTimer.Hours}h {switchingTimer.Minutes}m remaining");
                    messageLines.Add("You cannot access RvR zones until this timer expires.");

                    messageLines.Add($"time: {player.Client.Account.Realm_Timer_Last_Combat.AddMinutes(ServerProperties.Properties.REALM_SWITCH_RVR_TIMER_MINUTES)}");
                    if (Properties.ALLOW_IMMEDIATE_MAIN_REALM_RETURN)
                    {
                        messageLines.Add("You can return to your main realm immediately to bypass this timer.");
                    }
                }
                else
                {
                    messageLines.Add("RvR Access Timer: No restrictions");
                    messageLines.Add("You have full access to all zones.");
                }

                messageLines.Add("");

                // Updated RvR access logic: Show "Blocked" if player switched realms and timer is active
                bool canAccessRvR = RealmSwitchingTimer.CanAccessRvR(player);
                bool hasActiveTimer = switchingTimeLeft > 0;
                bool switchedFromMainRealm = !isInMainRealm && hasActiveTimer;

                string rvRAccess;
                if (switchedFromMainRealm)
                {
                    rvRAccess = "Blocked (switched from main realm)";
                }
                else if (canAccessRvR)
                {
                    rvRAccess = "Allowed";
                }
                else
                {
                    rvRAccess = "Blocked";
                }

                messageLines.Add($"RvR Zone Access: {rvRAccess}");

                // GM Debug: Show detailed access logic
                if (isGM)
                {
                    messageLines.Add($"CanAccessRvR() result: {canAccessRvR}");
                    messageLines.Add($"Has Active Timer: {hasActiveTimer}");
                    messageLines.Add($"Switched From Main Realm: {switchedFromMainRealm}");
                    messageLines.Add($"GM Privileges Bypass: {(player.Client.Account.PrivLevel > 1 ? "Yes" : "No")}");
                }

                messageLines.Add("");

                // Show system settings
                messageLines.Add("=== System Settings ===");
                messageLines.Add($"RvR Timer Duration: {Properties.REALM_SWITCH_RVR_TIMER_MINUTES} minutes");
                messageLines.Add($"Immediate Main Realm Return: {(Properties.ALLOW_IMMEDIATE_MAIN_REALM_RETURN ? "Enabled" : "Disabled")}");
            }
            else if (!Properties.REALM_SWITCHING_ENABLED)
            {
                messageLines.Add("=== Realm Switching ===");
                messageLines.Add("Realm switching system is disabled.");
            }

            client.Out.SendCustomTextWindow("Realm Timer Status", messageLines);
        }

        /// <summary>
        /// Get the main realm name for the player with debug information
        /// </summary>
        /// <param name="player">The player</param>
        /// <param name="showDebugInfo">Whether to show debug information</param>
        /// <returns>Main realm name or "None" if not set</returns>
        private string GetMainRealmName(BTPlayer player, bool showDebugInfo = false)
        {
            if (player?.Client?.Account == null)
                return "None (no account)";

            // Use Realm_Timer_Realm as the main realm identifier (as per RealmSwitchingTimer.cs)
            int mainRealmInt = player.Client.Account.Realm_Timer_Realm;

            // Debug: Show what's happening only for privileged players
            string debugInfo = showDebugInfo ? $" (DB value: {mainRealmInt})" : "";

            if (mainRealmInt == 0)
            {
                // Initialize main realm if not set (following RealmSwitchingTimer logic)
                RealmSwitchingTimer.IsMainRealm(player);
                mainRealmInt = player.Client.Account.Realm_Timer_Realm;
                debugInfo = showDebugInfo ? $" (initialized to: {mainRealmInt})" : "";
            }

            switch ((eRealm)mainRealmInt)
            {
                case eRealm.Albion:
                    return $"Albion{debugInfo}";
                case eRealm.Midgard:
                    return $"Midgard{debugInfo}";
                case eRealm.Hibernia:
                    return $"Hibernia{debugInfo}";
                default:
                    return $"None{debugInfo}";
            }
        }
    }
}