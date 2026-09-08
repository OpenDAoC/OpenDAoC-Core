using System.Collections.Generic;
using System.Linq;
using DOL.Database;

namespace DOL.GS
{
    public static class SpecSwapService
    {
        public static int NormalizeSpecSwapId(byte specSwapId)
        {
            return specSwapId < 1 || specSwapId > SpecSwapPolicy.MaximumSpecSlots ? 1 : specSwapId;
        }

        public static SpecSwapState GetState(BTPlayer player)
        {
            if (player?.DBCharacter == null)
                return SpecSwapState.Empty();

            int standingTier = GetStandingTier(player);
            int unlockedSlots = SpecSwapPolicy.GetUnlockedSpecSlots(standingTier);

            return new SpecSwapState
            {
                ActiveSpecSwapId = NormalizeSpecSwapId(player.DBCharacter.SpecSwapId),
                UnlockedSlots = unlockedSlots,
                MaximumSlots = SpecSwapPolicy.MaximumSpecSlots,
                StandingTier = standingTier,
                ThirdSlotUnlocked = unlockedSlots >= SpecSwapPolicy.MaximumSpecSlots
            };
        }

        /// <summary>
        /// How far the <see cref="EStandingBonus.UnlockSpecSwap"/> step unlock has opened: 1 from
        /// realm standing rank 2, 2 from rank 6. Nothing else opens a spec slot, so with realm
        /// standing switched off nobody swaps specs at all.
        /// </summary>
        public static int GetStandingTier(GamePlayer player)
        {
            return RealmStandingBonusMgr.GetBonusTier(player, EStandingBonus.UnlockSpecSwap);
        }

        /// <summary>Whether the player may swap specs at all.</summary>
        public static bool HasSpecSwapUnlock(GamePlayer player)
        {
            return GetStandingTier(player) >= 1;
        }

        /// <summary>
        /// True when the player may not swap specs, with the reason phrased for them. False leaves
        /// <paramref name="message"/> null.
        /// </summary>
        public static bool TryGetSpecSwapLockedMessage(GamePlayer player, out string message)
        {
            if (HasSpecSwapUnlock(player))
            {
                message = null;
                return false;
            }

            message = "You have not unlocked spec swapping. It needs the Spec Swap Unlock realm standing bonus, granted at realm standing rank 2.";
            return true;
        }

        public static bool TryValidateSwap(BTPlayer player, int targetSpecId, out string message)
        {
            message = null;

            if (player?.DBCharacter == null)
            {
                message = "You do not have a character loaded.";
                return false;
            }

            if (TryGetSpecSwapLockedMessage(player, out message))
                return false;

            SpecSwapState state = GetState(player);
            if (targetSpecId < 1 || targetSpecId > SpecSwapPolicy.MaximumSpecSlots)
            {
                message = $"Spec id must be between 1 and {SpecSwapPolicy.MaximumSpecSlots}.";
                return false;
            }

            if (targetSpecId > state.UnlockedSlots)
            {
                message = BuildLockedSlotMessage(targetSpecId);
                return false;
            }

            if (targetSpecId == state.ActiveSpecSwapId)
            {
                message = $"You are already on spec swap id #{targetSpecId}.";
                return false;
            }

            EnsureUnlockedSpecRows(player);

            if (!player.Specs.Any(spec => spec.SpecId == targetSpecId))
            {
                message = $"Spec swap #{targetSpecId} is not available.";
                return false;
            }

            return true;
        }

        public static string BuildSwapPrompt(int targetSpecId)
        {
            return $"WARNING: This will bring you back to Character Screen. Are you sure you want to change to spec swap #{targetSpecId}?";
        }

        public static void EnsureUnlockedSpecRows(BTPlayer player)
        {
            if (player?.DBCharacter == null)
                return;

            SpecSwapState state = GetState(player);
            IList<DBSpec> specs = player.Specs;
            bool changed = false;

            for (int specId = 1; specId <= state.UnlockedSlots; specId++)
            {
                if (specs.Any(spec => spec.SpecId == specId))
                    continue;

                var spec = new DBSpec
                {
                    DOLCharacters_ID = player.DBCharacter.ObjectId,
                    SerializedSpecs = player.ResetSerializedSpec(player.DBCharacter.SerializedSpecs),
                    SerializedRealmAbilities = string.Empty,
                    AutomaticBackupStyles = string.Empty,
                    Active = false,
                    SpecId = specId
                };

                specs.Add(spec);
                GameServer.Database.AddObject(spec);
                changed = true;
            }

            if (changed)
                GameServer.Database.SaveObject(specs);
        }

        public static void LoadForPlayer(BTPlayer player)
        {
            if (player?.DBCharacter == null)
                return;

            EnsureUnlockedSpecRows(player);
        }

        public static object ToPlayerInfo(BTPlayer player)
        {
            SpecSwapState state = GetState(player);
            return new
            {
                activeSpecSwapId = state.ActiveSpecSwapId,
                unlockedSlots = state.UnlockedSlots,
                maximumSlots = state.MaximumSlots,
                standingTier = state.StandingTier,
                thirdSlotUnlocked = state.ThirdSlotUnlocked,
                thirdSlotStandingRank = SpecSwapPolicy.ThirdSlotStandingRank
            };
        }

        private static string BuildLockedSlotMessage(int targetSpecId)
        {
            if (targetSpecId == SpecSwapPolicy.MaximumSpecSlots)
                return $"Spec swap #{targetSpecId} opens at realm standing rank {SpecSwapPolicy.ThirdSlotStandingRank}.";

            return $"Spec swap #{targetSpecId} is locked.";
        }
    }

    public sealed class SpecSwapState
    {
        public int ActiveSpecSwapId { get; set; }
        public int UnlockedSlots { get; set; }
        public int MaximumSlots { get; set; }

        /// <summary>Step of the standing unlock held: 0 none, 1 from rank 2, 2 from rank 6.</summary>
        public int StandingTier { get; set; }

        public bool ThirdSlotUnlocked { get; set; }

        public static SpecSwapState Empty()
        {
            return new SpecSwapState
            {
                ActiveSpecSwapId = 1,
                UnlockedSlots = SpecSwapPolicy.BaseUnlockedSpecSlots,
                MaximumSlots = SpecSwapPolicy.MaximumSpecSlots
            };
        }
    }
}
