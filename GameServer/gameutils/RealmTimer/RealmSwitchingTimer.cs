using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using System;
using System.Security.Principal;

namespace DOL.GS.Utils
{
    /// <summary>
    /// Utility class for handling realm switching with timer restrictions
    /// </summary>
    public static class RealmSwitchingTimer
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType); 
         

        /// <summary>
        /// Save player's realm information in memory without any database calls
        /// </summary>
        /// <param name="player">The player</param>
        /// <param name="targetRealm">The realm to record (uses current realm if None)</param>
        /// <returns>True if successful, false otherwise</returns>
        public static bool SwitchPlayerRealm(GamePlayer player, eRealm targetRealm = eRealm.None)
        {
            if (player?.Client?.Account == null)
            {
                if (Properties.LOG_REALM_SWITCHING)
                {
                    log.Error("SwitchPlayerRealm: Player or account is null");
                }
                return false;
            }

            if (!Properties.REALM_SWITCHING_ENABLED)
            {
                if (Properties.LOG_REALM_SWITCHING)
                {
                    log.Debug($"SwitchPlayerRealm: Realm switching disabled for player {player.Name}");
                }
                return false;
            }

            // Level requirement check
            if (player.Level < Properties.REALM_SWITCH_MINIMUM_LEVEL)
            {
                player.Out.SendMessage($"You need to reach level {Properties.REALM_SWITCH_MINIMUM_LEVEL} before you can explore other realms!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            // Use current realm if targetRealm is not specified
            eRealm realmToRecord = (targetRealm == eRealm.None) ? player.Realm : targetRealm;
            string realmString = GetRealmName(realmToRecord);
           
 
            // Store the recorded realm information
            player.Client.Account.Realm_Timer_Realm = (byte)targetRealm;
            player.Client.Account.Realm_Timer_Last_Combat = DateTime.UtcNow;  

            if (Properties.LOG_REALM_SWITCHING)
            {
                log.Info($"Player {player.Name} recorded non-main realm {realmString} in memory, starting penalty timer");
            } 

            player.Out.SendMessage($"You're now playing in {realmString}!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            /*
            string timeString;
            if (hours > 0)
            {
                timeString = remainingMinutes > 0 ?
                    $"{hours} hour{(hours > 1 ? "s" : "")} and {remainingMinutes} minute{(remainingMinutes > 1 ? "s" : "")}" :
                    $"{hours} hour{(hours > 1 ? "s" : "")}";
            }
            else
            {
                timeString = $"{remainingMinutes} minute{(remainingMinutes > 1 ? "s" : "")}";
            }

                player.Out.SendMessage($"RvR access will be available in {timeString}.", eChatType.CT_System, eChatLoc.CL_SystemWindow); 
            }*/  

            return true;
        }

        /// <summary>
        /// Get time remaining on realm switching timer
        /// </summary>
        /// <param name="player">The player</param>
        /// <returns>Minutes remaining on timer</returns>
        public static double GetTimeLeftOnTimer(GamePlayer player)
        {
            if (player?.Client?.Account == null)
                return 0;
            if (player.Client.Account.Realm_Timer_Realm == 0 || player.Client.Account.Realm_Timer_Last_Combat == null)
                return 0;

            return player.Client.Account.Realm_Timer_Last_Combat.AddMinutes(ServerProperties.Properties.REALM_SWITCH_RVR_TIMER_MINUTES).Subtract(DateTime.UtcNow).TotalMinutes;
        }

        /// <summary>
        /// Check if player is in their main realm
        /// </summary>
        /// <param name="player">The player</param>
        /// <returns>True if in main realm</returns>
        public static bool IsMainRealm(GamePlayer player)
        {
            if (player?.Client?.Account == null)
                return true;

            return player.Client.Account.Realm_Timer_Realm == (byte)player.Realm; 
        } 

        /// <summary>
        /// Cleans up old entries from memory to prevent unbounded growth
        /// </summary>
        /// <param name="olderThanHours">Entrys older than this many hours will be removed</param>
        public static void CleanupOldEntries(int olderThanHours = 24)
        {
            // Realm switching data is now stored on BTPlayer and cleaned up with player lifecycle.
            // Method kept for backwards compatibility with callers.
        }

        private static string GetRealmName(eRealm realm)
        {
            switch (realm)
            {
                case eRealm.Albion:
                    return "Albion";
                case eRealm.Midgard:
                    return "Midgard";
                case eRealm.Hibernia:
                    return "Hibernia";
                default:
                    return "None";
            }
        }

        /// <summary>
        /// Check if player can access RvR zones based on realm switching timer
        /// </summary>
        /// <param name="player">The player to check</param>
        /// <returns>True if player can access RvR, false otherwise</returns>
        public static bool CanAccessRvR(GamePlayer player)
        {
            if (!Properties.REALM_SWITCHING_ENABLED)
            {
                if (Properties.LOG_REALM_SWITCHING)
                {
                    log.Debug($"CanAccessRvR: REALM_SWITCHING_ENABLED is false for player {player?.Name}");
                }
                return true;
            }

            if (player == null)
            {
                if (Properties.LOG_REALM_SWITCHING)
                {
                    log.Debug("CanAccessRvR: Player is null");
                }
                return false;
            }

            if (player.Client.Account.PrivLevel > 1)
            {
                if (Properties.LOG_REALM_SWITCHING)
                {
                    log.Debug($"CanAccessRvR: Player {player.Name} has GM privileges (PrivLevel: {player.Client.Account.PrivLevel})");
                }
                return true;
            }
            if (player.Client.Account.Realm_Timer_Realm == 0)
            {
                return true;
            }

            // Check if player is in their main realm first
            bool isMainRealm = IsMainRealm(player);
 

            // Get time left on timer (this will auto-clear expired timers)
            double timeLeft = GetTimeLeftOnTimer(player);

            if (Properties.LOG_REALM_SWITCHING)
            {
                log.Debug($"CanAccessRvR: Player {player.Name}, Current Realm: {player.Realm},  Time Left: {timeLeft} minutes");
            }

            // If no time left or player is in main realm, allow access
            if (timeLeft <= 0 || isMainRealm)
            {
                if (Properties.LOG_REALM_SWITCHING)
                {
                    log.Debug($"CanAccessRvR: Allowing access for player {player.Name} - Timer expired or in main realm");
                }
                return true;
            }

            // Timer is still active and player is not in main realm, deny access
            if (Properties.LOG_REALM_SWITCHING)
            {
                log.Debug($"CanAccessRvR: DENYING access for player {player.Name} - not in main realm and timer active ({timeLeft:F1} minutes remaining)");
            }
            return false;
        }

        /// <summary>
        /// Check if player is trying to enter an RvR zone and handle accordingly
        /// </summary>
        /// <param name="player">The player</param>
        /// <param name="targetZone">The zone being entered</param>
        /// <returns>True if access is allowed, false otherwise</returns>
        public static bool CheckRvRZoneAccess(GamePlayer player, Zone targetZone)
        {
            if (!Properties.REALM_SWITCHING_ENABLED)
            {
                if (Properties.LOG_REALM_SWITCHING)
                {
                    log.Debug($"CheckRvRZoneAccess: REALM_SWITCHING_ENABLED is false for player {player.Name}");
                }
                return true;
            }

            if (targetZone == null || !IsRvRZone(targetZone))
            {
                if (Properties.LOG_REALM_SWITCHING)
                {
                    log.Debug($"CheckRvRZoneAccess: Zone {targetZone?.Description ?? "null"} is not RvR for player {player.Name}");
                }
                return true;
            }

            if (Properties.LOG_REALM_SWITCHING)
            {
                log.Debug($"CheckRvRZoneAccess: Player {player.Name} trying to enter RvR zone {targetZone.Description}");
            }

            if (CanAccessRvR(player))
            {
                if (Properties.LOG_REALM_SWITCHING)
                {
                    log.Debug($"CheckRvRZoneAccess: Player {player.Name} can access RvR - allowed");
                }
                return true;
            }

            double timeLeft = GetTimeLeftOnTimer(player);
            int minutesLeft = (int)Math.Ceiling(timeLeft);
            int hoursLeft = minutesLeft / 60;
            int remainingMins = minutesLeft % 60;

            string friendlyTimeLeft;
            if (hoursLeft > 0)
            {
                friendlyTimeLeft = remainingMins > 0 ?
                    $"{hoursLeft}h {remainingMins}m" :
                    $"{hoursLeft}h";
            }
            else
            {
                friendlyTimeLeft = $"{remainingMins}m";
            }

            if (Properties.LOG_REALM_SWITCHING)
            {
                log.Info($"CheckRvRZoneAccess: DENYING access to RvR zone {targetZone.Description} for player {player.Name}, time left: {timeLeft} minutes");
            }

            player.Out.SendMessage($"RvR access blocked for {friendlyTimeLeft} more.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("Return to your home realm for access to RvR!", eChatType.CT_Broadcast, eChatLoc.CL_SystemWindow);

            bool moveResult = player.MoveToBind();

            if (Properties.LOG_REALM_SWITCHING)
            {
                log.Info($"CheckRvRZoneAccess: MoveToBind result for player {player.Name}: {moveResult}");
            }

            return false;
        }

        /// <summary>
        /// Check if a zone is an RvR zone
        /// </summary>
        /// <param name="zone">The zone to check</param>
        /// <returns>True if zone is RvR</returns>
        private static bool IsRvRZone(Zone zone)
        {
            if (zone == null)
                return false;

            return zone.IsRvR;
        }
         
         
    }
}