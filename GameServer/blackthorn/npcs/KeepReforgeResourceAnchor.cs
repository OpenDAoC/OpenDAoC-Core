using System.Collections;
using System.Collections.Generic;

namespace DOL.GS
{
    public class KeepReforgeResourceAnchor : GameNPC
    {
        public const int ResourceSpawnRadius = 1000;

        public override bool Interact(GamePlayer player)
        {
            if (player?.Client?.Account?.PrivLevel >= (uint)ePrivLevel.GM)
                SayTo(player, $"Keep reforge resources can spawn within {ResourceSpawnRadius} units of this anchor.");

            return base.Interact(player);
        }

        public override IList GetExamineMessages(GamePlayer player)
        {
            List<string> messages = [];
            if (player?.Client?.Account?.PrivLevel >= (uint)ePrivLevel.GM)
                messages.Add($"Keep reforge resource anchor. Spawn radius: {ResourceSpawnRadius}.");

            return messages;
        }

        public override bool IsVisibleTo(GameObject checkObject)
        {
            return checkObject is GamePlayer player
                && player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM;
        }
    }
}
