using DOL.Database;
using DOL.GS.PacketHandler;
using System;
using System.Linq;

namespace DOL.GS
{
    public static class CharacterModeRules
    {
        public const string I50RaceWinnerParamKey = "race_winner";
        public const string I50TrailblazerParamKey = "Trailblazer";
        public const string I50RewardMockPropertyKey = "mock_i50_reward";
        private static readonly DateTime I50RewardWarningCreationCutoff = new(2026, 8, 25);
        private const int RaceTo50MaximumHelperLevelDifference = 10;
        private const int RaceTo50RestrictedPickupLevel = 20;
        private const int RaceTo50MaximumEarlyItemLevelDifference = 5;
        private const long RaceTo50MaximumEarlyItemValue = 10 * 10000;

        public static bool IsRaceTo50(GamePlayer player)
        {
            return player?.HasCharacterMode(CharacterMode.RaceTo50) == true;
        }

        public static bool IsI50(GamePlayer player)
        {
            return player?.HasCharacterMode(CharacterMode.I50) == true;
        }

        public static bool ShouldShowI50RewardWarning(int level, DateTime creationDate)
        {
            return level > 1 && level < 50 && creationDate.Date < I50RewardWarningCreationCutoff;
        }

        public static bool CanUseI50MasterTrainer(int level)
        {
            return level == 50;
        }

        public static int GetI50RealmLevel(bool isRaceWinner, bool isTrailblazer)
        {
            if (isRaceWinner)
                return 60;

            return isTrailblazer ? 50 : 40;
        }

        public static long GetI50RealmPointReward(bool isRaceWinner, bool isTrailblazer)
        {
            return GamePlayer.REALMPOINTS_FOR_LEVEL[GetI50RealmLevel(isRaceWinner, isTrailblazer)];
        }

        public static bool HasAccountCustomParam(DbAccountXCustomParam[] customParams, string keyName)
        {
            if (customParams == null || string.IsNullOrWhiteSpace(keyName))
                return false;

            return customParams.Any(param =>
                string.Equals(param?.KeyName, keyName, StringComparison.OrdinalIgnoreCase));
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

            GamePlayer playerOwner = null;
            foreach (IGameStaticItemOwner owner in item.Owners)
            {
                if (GameStaticItemTimed.TryGetGamePlayerOwner(owner, out playerOwner))
                    break;
            }

            if (playerOwner != null)
                return CanInteract(player, playerOwner, quiet);

            if (!IsRaceTo50(player))
                return true;

            if (!quiet)
                player.Out.SendMessage("Race to 50 characters cannot pick up player-dropped items from other characters.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            return false;
        }

        public static bool CanPickUpGroundItem(GamePlayer player, DbInventoryItem item, bool quiet = false)
        {
            // Ethereal orbs are race-event drops and must remain collectible even when
            // their item level is above the normal early Race to 50 pickup limit.
            if (item == null || IsEtherealOrb(item) || !IsRaceTo50(player) || player.Level >= RaceTo50RestrictedPickupLevel)
                return true;

            int itemCount = Math.Max(1, item.Count);
            bool exceedsValueLimit = item.Price > RaceTo50MaximumEarlyItemValue / itemCount;
            bool exceedsLevelLimit = item.Level > player.Level + RaceTo50MaximumEarlyItemLevelDifference;

            if (!exceedsValueLimit && !exceedsLevelLimit)
                return true;

            if (!quiet)
            {
                string reason = exceedsValueLimit && exceedsLevelLimit
                    ? "it is worth more than 10 gold and more than 5 levels above you"
                    : exceedsValueLimit
                        ? "it is worth more than 10 gold"
                        : "it is more than 5 levels above you";
                player.Out.SendMessage($"Race to 50 characters below level 20 cannot pick up this item because {reason}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            return false;
        }

        private static bool IsEtherealOrb(DbInventoryItem item)
        {
            return item.Id_nb?.Contains("ethereal_orb_", StringComparison.OrdinalIgnoreCase) == true;
        }
    }
}
