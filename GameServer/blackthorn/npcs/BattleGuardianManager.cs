using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace Blackthorn.GS
{
    /// <summary>
    /// Legacy Manager for Battle Guardian NPCs - delegates to BattleGuardianService
    /// This class is kept for backward compatibility
    /// </summary>
    public static class BattleGuardianManager
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        
        /// <summary>
        /// Initialize the Battle Guardian manager
        /// This now delegates to BattleGuardianService
        /// </summary>
        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            // This is now handled by BattleGuardianService
            // No need to do anything here, kept for compatibility
            
            if (log.IsInfoEnabled)
                log.Info("BattleGuardianManager initialized (delegating to BattleGuardianService)");
        }
          

        /// <summary>
        /// Spawn a new Battle Guardian - delegates to BattleGuardianService
        /// </summary>
        /// <param name="count">Number of guardians to spawn</param>
        /// <returns>Number of guardians successfully spawned</returns>
        public static int SpawnGuardian(int count = 1)
        {
            return BattleGuardianService.SpawnGuardian(count);
        }

        /// <summary>
        /// Gets the list of active Battle Guardians
        /// </summary>
        public static List<BattleGuardianNPC> GetActiveGuardians()
        {
            return BattleGuardianService.GetActiveGuardians();
        }
        
        /// <summary>
        /// Handles the /battleguardian command - removed as part of simplification
        /// </summary>
        public static bool OnBattleGuardianCommand(GameClient client, string[] args)
        {
            if (client == null || client.Player == null)
                return false;
                
            // Command handling removed as part of simplification
            client.Out.SendMessage("Battle Guardian commands have been removed. The system now runs automatically.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return true;
        }
        
        // All command-related methods have been removed as part of simplification

        // All command-related methods have been removed as part of simplification
    }
}
