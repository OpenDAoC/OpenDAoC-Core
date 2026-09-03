using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public static class SpecSwapService
    {
        public const string LuminescentExeregumStoneId = "luminescent_exeregum_stone";
        public const string LuminescentExeregumDragonStoneId = "luminescent_exeregum_stone_dragon";
        public const string LuminescentExerpiseStoneId = "luminescent_exerpise_stone";
        public const string LuminescentExerpiseDragonStoneId = "luminescent_exerpise_stone_dragon";
        public const string RespecFullStoneId = "respec_full";
        public const string RespecFullBpStoneId = "respec_full_bp";
        public const string RespecRealmStoneId = "respec_realm";

        private static readonly object DataObjectRegistrationLock = new();
        private static bool DataObjectsRegistered;

        private static readonly HashSet<string> SpecSwapStoneIds = new(StringComparer.OrdinalIgnoreCase)
        {
            LuminescentExeregumStoneId,
            LuminescentExeregumDragonStoneId,
            LuminescentExerpiseStoneId,
            LuminescentExerpiseDragonStoneId,
            RespecFullStoneId,
            RespecFullBpStoneId,
            RespecRealmStoneId
        };

        public static int NormalizeSpecSwapId(byte specSwapId)
        {
            return specSwapId < 1 || specSwapId > SpecSwapPolicy.MaximumSpecSlots ? 1 : specSwapId;
        }

        public static bool IsSpecSwapStone(DbInventoryItem item)
        {
            return item != null && SpecSwapStoneIds.Contains(NormalizeItemId(item.Id_nb));
        }

        public static string NormalizeItemId(string itemId)
        {
            return (itemId ?? string.Empty).Trim().Replace(' ', '_').ToLowerInvariant();
        }

        public static SpecSwapState GetState(BTPlayer player)
        {
            if (player?.DBCharacter == null)
                return SpecSwapState.Empty();

            DBSpecSwapSettings settings = GetOrCreateSettings(player);
            int investedStoneCount = Math.Min(settings.InvestedStoneCount, SpecSwapPolicy.MaximumPermanentStoneUnlocks);
            int unlockedSlots = SpecSwapPolicy.GetUnlockedSpecSlots(investedStoneCount);
            int freeSwapSlots = SpecSwapPolicy.GetFreeSpecSwapSlots(investedStoneCount);

            return new SpecSwapState
            {
                ActiveSpecSwapId = NormalizeSpecSwapId(player.DBCharacter.SpecSwapId),
                UnlockedSlots = unlockedSlots,
                MaximumSlots = SpecSwapPolicy.MaximumSpecSlots,
                FreeSwapSlots = freeSwapSlots,
                InvestedStoneCount = investedStoneCount,
                MaximumPermanentStoneUnlocks = SpecSwapPolicy.MaximumPermanentStoneUnlocks,
                HasThirdSlotStanding = false,
                ThirdSlotUnlocked = unlockedSlots >= SpecSwapPolicy.MaximumSpecSlots,
                ThirdSlotRequiresStanding = true,
                PaidSpecSwapCost = SpecSwapPolicy.PaidSpecSwapCost,
                SecondSlotFeeWaived = SpecSwapPolicy.IsSpecSwapFeeWaived(2, investedStoneCount),
                ThirdSlotFeeWaived = SpecSwapPolicy.IsSpecSwapFeeWaived(3, investedStoneCount),
                RequiredStoneCountForSecondSlot = SpecSwapPolicy.StonesRequiredForSecondSpecSlot,
                RequiredStoneCountForThirdSlot = SpecSwapPolicy.StonesRequiredForThirdSpecSlot
            };
        }

        /// <summary>
        /// Whether the player may swap specs at all. It is the <see cref="EStandingBonus.UnlockSpecSwap"/>
        /// standing bonus that opens it, but GRANT_SPEC_SWAP hands it to everyone while the system is
        /// still being tested.
        /// </summary>
        public static bool HasSpecSwapUnlock(GamePlayer player)
        {
            if (ServerProperties.Properties.GRANT_SPEC_SWAP || !RealmStandingService.IsEnabled)
                return true;

            return RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.UnlockSpecSwap, value: out _);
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
                message = BuildLockedSlotMessage(state, targetSpecId);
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

            long swapCost = GetSwapCost(player, targetSpecId);
            if (swapCost > 0 && player.GetCurrentMoney() < swapCost)
            {
                message = BuildPaidSwapBlockedMessage(targetSpecId, swapCost);
                return false;
            }

            return true;
        }

        public static string BuildSwapPrompt(BTPlayer player, int targetSpecId)
        {
            long swapCost = GetSwapCost(player, targetSpecId);
            string costText = swapCost > 0
                ? $"This swap costs {Money.GetString(swapCost)}."
                : "This swap is free.";

            return $"WARNING: {costText} This will bring you back to Character Screen. Are you sure you want to change to spec swap #{targetSpecId}?";
        }

        public static long GetSwapCost(BTPlayer player, int targetSpecId)
        {
            return player?.DBCharacter == null ? 0 : GetSwapCost(GetState(player), targetSpecId, HasFreeSpecSwapEligibility(player));
        }

        public static long GetSwapCost(SpecSwapState state, int targetSpecId, bool hasFreeRespecEligibility = false)
        {
            if (targetSpecId <= 1 || state == null)
                return 0;

            return SpecSwapPolicy.IsSpecSwapFeeWaived(targetSpecId, state.InvestedStoneCount, hasFreeRespecEligibility)
                ? 0
                : SpecSwapPolicy.PaidSpecSwapCost;
        }

        public static bool HasFreeSpecSwapEligibility(GamePlayer player)
        {
            return ServerProperties.Properties.FREE_RESPEC || RespecWindowPolicy.IsEligibleForFreeRespec(player);
        }

        public static bool TryCollectSwapCost(BTPlayer player, int targetSpecId, out long collectedCost, out string message)
        {
            collectedCost = 0;
            message = null;

            if (player?.DBCharacter == null)
            {
                message = "You do not have a character loaded.";
                return false;
            }

            long swapCost = GetSwapCost(player, targetSpecId);
            if (swapCost <= 0)
                return true;

            if (!player.RemoveMoney(swapCost, $"You pay {{0}} to use spec swap #{targetSpecId}.", eChatType.CT_System, eChatLoc.CL_SystemWindow))
            {
                message = BuildPaidSwapBlockedMessage(targetSpecId, swapCost);
                return false;
            }

            collectedCost = swapCost;
            return true;
        }

        public static int InvestStone(BTPlayer player, DbInventoryItem item, GameNPC trainer)
        {
            if (player?.DBCharacter == null || !IsSpecSwapStone(item))
                return 0;

            DBSpecSwapSettings settings = GetOrCreateSettings(player);
            if (settings.InvestedStoneCount >= SpecSwapPolicy.MaximumPermanentStoneUnlocks)
            {
                player.Out.SendMessage("You have already made every paid spec swap slot free.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return settings.InvestedStoneCount;
            }

            if (!TryFindInventoryItem(player, item, out DbInventoryItem inventoryItem))
            {
                player.Out.SendMessage("That respec stone is no longer in your inventory.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return settings.InvestedStoneCount;
            }

            player.Inventory.RemoveCountFromStack(inventoryItem, 1);
            if (trainer != null)
                InventoryLogging.LogInventoryAction(player, trainer, eInventoryActionType.Merchant, inventoryItem.Template);
            else
                InventoryLogging.LogInventoryAction(player, "(spec swap)", eInventoryActionType.Merchant, inventoryItem.Template);

            settings.InvestedStoneCount++;
            settings.UpdatedAt = DateTime.UtcNow;
            settings.Dirty = true;
            GameServer.Database.SaveObject(settings);

            EnsureUnlockedSpecRows(player);
            player.Out.SendMessage(BuildStoneInvestedMessage(inventoryItem, GetState(player)), eChatType.CT_System, eChatLoc.CL_PopupWindow);
            player.WebSocket?.SendPlayerInfo();
            return settings.InvestedStoneCount;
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

            player.SpecSwapSettings = LoadOrCreateSettings(player);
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
                freeSwapSlots = state.FreeSwapSlots,
                feeWaivedSlots = state.FreeSwapSlots,
                paidSlotsMadeFree = state.InvestedStoneCount,
                investedStoneCount = state.InvestedStoneCount,
                maximumPermanentStoneUnlocks = state.MaximumPermanentStoneUnlocks,
                isRealmLoyalToCurrentRealm = state.HasThirdSlotStanding,
                thirdSlotUnlocked = state.ThirdSlotUnlocked,
                thirdSlotRequiresRealmLoyalty = state.ThirdSlotRequiresStanding,
                hasThirdSlotStanding = state.HasThirdSlotStanding,
                thirdSlotRequiresStanding = state.ThirdSlotRequiresStanding,
                paidSpecSwapCost = state.PaidSpecSwapCost,
                paidSpecSwapCostText = Money.GetShortString(state.PaidSpecSwapCost),
                secondSlotFeeWaived = state.SecondSlotFeeWaived,
                thirdSlotFeeWaived = state.ThirdSlotFeeWaived,
                requiredStoneCountForSecondSlotFreeSwap = state.RequiredStoneCountForSecondSlot,
                requiredStoneCountForThirdSlotFreeSwap = state.RequiredStoneCountForThirdSlot,
                requiredStoneCountForSecondSlot = state.RequiredStoneCountForSecondSlot,
                requiredStoneCountForThirdSlot = state.RequiredStoneCountForThirdSlot
            };
        }

        private static string BuildLockedSlotMessage(SpecSwapState state, int targetSpecId)
        {
            return $"Spec swap #{targetSpecId} is locked.";
        }

        private static string BuildPaidSwapBlockedMessage(int targetSpecId, long swapCost)
        {
            int requiredStones = SpecSwapPolicy.GetRequiredStoneCountForFreeSwap(targetSpecId);
            string stoneText = requiredStones == 1 ? "1 respec stone" : $"{requiredStones} respec stones";
            return $"Spec swap #{targetSpecId} costs {Money.GetString(swapCost)} until you give a trainer {stoneText} for spec swapping.";
        }

        private static string BuildStoneInvestedMessage(DbInventoryItem item, SpecSwapState state)
        {
            if (state.InvestedStoneCount == SpecSwapPolicy.StonesRequiredForSecondSpecSlot)
                return $"Your {item.Name} has made spec swap #2 free forever.";

            return $"Your {item.Name} has made spec swap #3 free forever while you are realm loyal.";
        }

        private static DBSpecSwapSettings GetOrCreateSettings(BTPlayer player)
        {
            if (player?.SpecSwapSettings != null)
                return player.SpecSwapSettings;

            DBSpecSwapSettings settings = LoadOrCreateSettings(player);
            player.SpecSwapSettings = settings;
            return settings;
        }

        private static DBSpecSwapSettings LoadOrCreateSettings(BTPlayer player)
        {
            EnsureDataObjectsRegistered();

            DBSpecSwapSettings settings = GameServer.Database.SelectObject<DBSpecSwapSettings>(
                DB.Column(nameof(DBSpecSwapSettings.DOLCharacters_ID)).IsEqualTo(player.DBCharacter.ObjectId));

            if (settings != null)
                return settings;

            DateTime now = DateTime.UtcNow;
            settings = new DBSpecSwapSettings
            {
                DOLCharacters_ID = player.DBCharacter.ObjectId,
                InvestedStoneCount = 0,
                CreatedAt = now,
                UpdatedAt = now
            };
            GameServer.Database.AddObject(settings);
            return settings;
        }

        private static void EnsureDataObjectsRegistered()
        {
            if (DataObjectsRegistered)
                return;

            lock (DataObjectRegistrationLock)
            {
                if (DataObjectsRegistered)
                    return;

                GameServer.Database.RegisterDataObject(typeof(DBSpecSwapSettings));
                DataObjectsRegistered = true;
            }
        }

        internal static bool TryFindInventoryItem(GamePlayer player, DbInventoryItem item, out DbInventoryItem inventoryItem)
        {
            inventoryItem = null;
            if (player?.Inventory == null || item == null)
                return false;

            DbInventoryItem slottedItem = player.Inventory.GetItem((eInventorySlot)item.SlotPosition);
            if (IsSameInventoryItem(slottedItem, item))
            {
                inventoryItem = slottedItem;
                return true;
            }

            inventoryItem = player.Inventory
                .GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                .FirstOrDefault(candidate => IsSameInventoryItem(candidate, item));

            return inventoryItem != null;
        }

        private static bool IsSameInventoryItem(DbInventoryItem candidate, DbInventoryItem original)
        {
            if (candidate == null || original == null)
                return false;

            if (!string.IsNullOrEmpty(candidate.ObjectId) && string.Equals(candidate.ObjectId, original.ObjectId, StringComparison.Ordinal))
                return true;

            return candidate.SlotPosition == original.SlotPosition
                && string.Equals(candidate.Id_nb, original.Id_nb, StringComparison.OrdinalIgnoreCase)
                && candidate.OwnerID == original.OwnerID;
        }
    }

    public sealed class SpecSwapState
    {
        public int ActiveSpecSwapId { get; set; }
        public int UnlockedSlots { get; set; }
        public int MaximumSlots { get; set; }
        public int FreeSwapSlots { get; set; }
        public int InvestedStoneCount { get; set; }
        public int MaximumPermanentStoneUnlocks { get; set; }
        public bool HasThirdSlotStanding { get; set; }
        public bool ThirdSlotUnlocked { get; set; }
        public bool ThirdSlotRequiresStanding { get; set; }
        public long PaidSpecSwapCost { get; set; }
        public bool SecondSlotFeeWaived { get; set; }
        public bool ThirdSlotFeeWaived { get; set; }
        public int RequiredStoneCountForSecondSlot { get; set; }
        public int RequiredStoneCountForThirdSlot { get; set; }

        public static SpecSwapState Empty()
        {
            return new SpecSwapState
            {
                ActiveSpecSwapId = 1,
                UnlockedSlots = SpecSwapPolicy.BaseUnlockedSpecSlots,
                MaximumSlots = SpecSwapPolicy.MaximumSpecSlots,
                FreeSwapSlots = 1,
                MaximumPermanentStoneUnlocks = SpecSwapPolicy.MaximumPermanentStoneUnlocks,
                ThirdSlotRequiresStanding = true,
                PaidSpecSwapCost = SpecSwapPolicy.PaidSpecSwapCost,
                RequiredStoneCountForSecondSlot = SpecSwapPolicy.StonesRequiredForSecondSpecSlot,
                RequiredStoneCountForThirdSlot = SpecSwapPolicy.StonesRequiredForThirdSpecSlot
            };
        }
    }
}
