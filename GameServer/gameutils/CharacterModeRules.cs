using DOL.Database;
using DOL.GS.PacketHandler;
using System.Linq;

namespace DOL.GS
{
    public static class CharacterModeRules
    {
        private const int RaceTo50MaximumHelperLevelDifference = 10;

        public static bool IsRaceTo50(GamePlayer player)
        {
            return player?.HasCharacterMode(CharacterMode.RaceTo50) == true;
        }

        public static bool IsI50(GamePlayer player)
        {
            return player?.HasCharacterMode(CharacterMode.I50) == true;
        }

        public static bool HasRaceTo50Mismatch(GamePlayer first, GamePlayer second)
        {
            if (first == null || second == null)
                return false;

            return IsRaceTo50(first) != IsRaceTo50(second);
        }

        public static bool CanInteract(GamePlayer source, GamePlayer target, bool quiet = false)
        {
            if (HasRaceTo50Mismatch(source, target))
            {
                if (!quiet)
                    source?.Out.SendMessage("Race to 50 characters can only interact with other Race to 50 characters.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                return false;
            }

            if (IsRaceTo50(source) && target.Level >= source.Level + RaceTo50MaximumHelperLevelDifference
                || IsRaceTo50(target) && source.Level >= target.Level + RaceTo50MaximumHelperLevelDifference)
            {
                if (!quiet)
                    source?.Out.SendMessage("Race to 50 characters cannot group, trade, or receive helpful spells from a player 10 or more levels higher.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                return false;
            }

            return true;
        }

        public static bool CanUseSharedEconomy(GamePlayer player, bool quiet = false)
        {
            if (!IsRaceTo50(player))
                return true;

            if (!quiet)
                player.Out.SendMessage("Race to 50 characters cannot use shared account, housing, market, or consignment resources.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            return false;
        }

        public static bool CanUseSharedCrafting(GamePlayer player, bool quiet = false)
        {
            if (!IsRaceTo50(player))
                return true;

            if (!quiet)
                player.Out.SendMessage("Race to 50 characters cannot use shared crafting assistance.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            return false;
        }

        public static bool CanUseGuildSystems(GamePlayer player, bool quiet = false)
        {
            if (!IsRaceTo50(player))
                return true;

            if (!quiet)
                player.Out.SendMessage("Race to 50 characters cannot use guild systems during the event.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            return false;
        }

        public static bool CanPickUpPlayerDiscardedItem(GamePlayer player, WorldInventoryItem item, bool quiet = false)
        {
            if (player == null || item?.IsPlayerDiscarded != true)
                return true;

            if (item.IsOwner(player))
                return true;

            GamePlayer playerOwner = item.Owners.OfType<GamePlayer>().FirstOrDefault();

            if (playerOwner != null)
                return CanInteract(player, playerOwner, quiet);

            if (!IsRaceTo50(player))
                return true;

            if (!quiet)
                player.Out.SendMessage("Race to 50 characters cannot pick up player-dropped items from other characters.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            return false;
        }
    }
}
