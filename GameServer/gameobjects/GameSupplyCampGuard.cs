using DOL.AI.Brain;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public class GameSupplyCampGuard : GameNPC
    {
        // Reference to parent camp
        public GameSupplyCamp Camp { get; set; }

        // Guard position index (0, 1, or 2 for tier 1, 2, 3)
        public byte GuardIndex { get; set; }

        // Database tracking ID
        public string GuardInstanceID { get; set; }

        public GameSupplyCampGuard()
        {
            RespawnInterval = -1; // Never respawn
            SetOwnBrain(new GuardBrain { Body = this });
        }

        // Override AddToWorld to ensure no respawn
        public override bool AddToWorld()
        {
            bool success = base.AddToWorld();

            if (success)
            {
                RespawnInterval = -1; // Ensure no respawn
            }

            return success;
        }

        // Override Die to prevent respawn and notify camp
        public override void Die(GameObject killer)
        {
            base.Die(killer);

            // Notify camp of guard death
            Camp?.OnGuardKilled(this, killer);

            // Ensure no respawn
            RespawnInterval = -1;

            // Award kill credit to player
            if (killer is GamePlayer player)
            {
                player.Out.SendMessage($"You have slain a supply camp guard!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
    }
}