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
        public const string LuminescentExerpiseStoneId = "luminescent_exerpise_stone";
        public const string StoneAllowanceSource = "StoneAllowance";
        public const string GoldSource = "Gold";

        private static readonly object DataObjectRegistrationLock = new();
        private static bool DataObjectsRegistered;

        private static readonly HashSet<string> SpecSwapStoneIds = new(StringComparer.OrdinalIgnoreCase)
        {
            LuminescentExeregumStoneId,
            LuminescentExerpiseStoneId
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

            RealmLoyaltyState loyalty = player.Client == null ? RealmLoyaltyState.Empty() : RealmLoyaltyService.GetState(player.Client);
            bool isLoyalToCurrentRealm = loyalty.IsActive && loyalty.Realm == (int)player.Realm;
            int unlockedSlots = SpecSwapPolicy.GetUnlockedSpecSlots(isLoyalToCurrentRealm, loyalty.Tier);
            DBSpecSwapSettings settings = GetOrCreateSettings(player);
            List<DBSpecSwapUsage> recentUsages = GetRecentUsages(player);
            int usedStoneSwaps = recentUsages.Count(usage => string.Equals(usage.Source, StoneAllowanceSource, StringComparison.OrdinalIgnoreCase));
            int remainingStoneSwaps = SpecSwapPolicy.GetRemainingStoneSwaps(settings.InvestedStoneCount, usedStoneSwaps);

            return new SpecSwapState
            {
                ActiveSpecSwapId = NormalizeSpecSwapId(player.DBCharacter.SpecSwapId),
                UnlockedSlots = unlockedSlots,
                MaximumSlots = SpecSwapPolicy.MaximumSpecSlots,
                ThirdSlotRequiredTier = SpecSwapPolicy.ThirdSpecSlotLoyaltyTier,
                ThirdSlotRequiredTierName = "Loyalist III",
                ThirdSlotUnlocked = unlockedSlots >= SpecSwapPolicy.MaximumSpecSlots,
                InvestedStoneCount = settings.InvestedStoneCount,
                UsedStoneSwapsLast24Hours = usedStoneSwaps,
                RemainingStoneSwaps = remainingStoneSwaps,
                GoldFallbackCostCopper = SpecSwapPolicy.GoldFallbackCostCopper,
                GoldFallbackCostText = Money.GetString(SpecSwapPolicy.GoldFallbackCostCopper),
                CanAffordGoldFallback = player.GetCurrentMoney() >= SpecSwapPolicy.GoldFallbackCostCopper,
                NextStoneAllowanceResetAt = GetNextStoneAllowanceResetAt(recentUsages, settings.InvestedStoneCount, usedStoneSwaps)
            };
        }

        public static bool TryValidateSwap(BTPlayer player, int targetSpecId, out string message)
        {
            message = null;

            if (player?.DBCharacter == null)
            {
                message = "You do not have a character loaded.";
                return false;
            }

            SpecSwapState state = GetState(player);
            if (targetSpecId < 1 || targetSpecId > SpecSwapPolicy.MaximumSpecSlots)
            {
                message = $"Spec id must be between 1 and {SpecSwapPolicy.MaximumSpecSlots}.";
                return false;
            }

            if (targetSpecId > state.UnlockedSlots)
            {
                message = $"Spec swap #{targetSpecId} unlocks at {state.ThirdSlotRequiredTierName}.";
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

            if (state.RemainingStoneSwaps <= 0 && !state.CanAffordGoldFallback)
            {
                message = $"You have no invested spec swaps available in the last 24 hours and need {state.GoldFallbackCostText} to swap now.";
                return false;
            }

            return true;
        }

        public static string BuildSwapPrompt(BTPlayer player, int targetSpecId)
        {
            SpecSwapState state = GetState(player);
            string paymentText = state.RemainingStoneSwaps > 0
                ? $"This will use one invested spec swap. {state.RemainingStoneSwaps - 1} will remain for this 24 hour window."
                : $"This will cost {state.GoldFallbackCostText}.";

            return $"WARNING: This will bring you back to Character Screen. {paymentText} Are you sure you want to change to spec swap #{targetSpecId}?";
        }

        public static SpecSwapPayment BeginPayment(BTPlayer player, int fromSpecId, int toSpecId, out string message)
        {
            message = null;
            SpecSwapState state = GetState(player);

            if (state.RemainingStoneSwaps > 0)
            {
                return new SpecSwapPayment
                {
                    Source = StoneAllowanceSource,
                    FromSpecId = fromSpecId,
                    ToSpecId = toSpecId
                };
            }

            if (!player.RemoveMoney(SpecSwapPolicy.GoldFallbackCostCopper))
            {
                message = $"You need {state.GoldFallbackCostText} to spec swap now.";
                return null;
            }

            InventoryLogging.LogInventoryAction(player, "(spec swap)", eInventoryActionType.Merchant, SpecSwapPolicy.GoldFallbackCostCopper);
            player.Out.SendMessage($"You pay {state.GoldFallbackCostText} to change your spec swap.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            return new SpecSwapPayment
            {
                Source = GoldSource,
                FromSpecId = fromSpecId,
                ToSpecId = toSpecId,
                CostCopper = SpecSwapPolicy.GoldFallbackCostCopper,
                GoldSpent = true
            };
        }

        public static void CommitPayment(BTPlayer player, SpecSwapPayment payment)
        {
            if (player?.DBCharacter == null || payment == null)
                return;

            EnsureDataObjectsRegistered();

            GameServer.Database.AddObject(new DBSpecSwapUsage
            {
                DOLCharacters_ID = player.DBCharacter.ObjectId,
                UsedAt = DateTime.UtcNow,
                FromSpecId = payment.FromSpecId,
                ToSpecId = payment.ToSpecId,
                Source = payment.Source,
                CostCopper = payment.CostCopper
            });

            player.WebSocket?.SendPlayerInfo();
        }

        public static void RefundPayment(BTPlayer player, SpecSwapPayment payment)
        {
            if (player == null || payment?.GoldSpent != true)
                return;

            player.AddMoney(EMoneySource.Unknown, payment.CostCopper);
            player.Out.SendMessage($"Your {Money.GetString(payment.CostCopper)} spec swap payment was refunded.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public static int InvestStone(BTPlayer player, DbInventoryItem item, GameNPC trainer)
        {
            if (player?.DBCharacter == null || !IsSpecSwapStone(item))
                return 0;

            if (!TryFindInventoryItem(player, item, out DbInventoryItem inventoryItem))
            {
                player.Out.SendMessage("That respec stone is no longer in your inventory.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return 0;
            }

            player.Inventory.RemoveCountFromStack(inventoryItem, 1);
            if (trainer != null)
                InventoryLogging.LogInventoryAction(player, trainer, eInventoryActionType.Merchant, inventoryItem.Template);
            else
                InventoryLogging.LogInventoryAction(player, "(spec swap)", eInventoryActionType.Merchant, inventoryItem.Template);

            DBSpecSwapSettings settings = GetOrCreateSettings(player);
            settings.InvestedStoneCount++;
            settings.UpdatedAt = DateTime.UtcNow;
            settings.Dirty = true;
            GameServer.Database.SaveObject(settings);

            player.Out.SendMessage($"Your {inventoryItem.Name} has been invested for spec swapping. You now have {settings.InvestedStoneCount} invested spec swap use{(settings.InvestedStoneCount == 1 ? "" : "s")} per 24 hours.", eChatType.CT_System, eChatLoc.CL_PopupWindow);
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

        public static object ToPlayerInfo(BTPlayer player)
        {
            SpecSwapState state = GetState(player);
            return new
            {
                activeSpecSwapId = state.ActiveSpecSwapId,
                unlockedSlots = state.UnlockedSlots,
                maximumSlots = state.MaximumSlots,
                thirdSlotRequiredTier = state.ThirdSlotRequiredTier,
                thirdSlotRequiredTierName = state.ThirdSlotRequiredTierName,
                thirdSlotUnlocked = state.ThirdSlotUnlocked,
                investedStoneCount = state.InvestedStoneCount,
                usedStoneSwapsLast24Hours = state.UsedStoneSwapsLast24Hours,
                remainingStoneSwaps = state.RemainingStoneSwaps,
                goldFallbackCostCopper = state.GoldFallbackCostCopper,
                goldFallbackCostText = state.GoldFallbackCostText,
                canAffordGoldFallback = state.CanAffordGoldFallback,
                nextStoneAllowanceResetAt = state.NextStoneAllowanceResetAt
            };
        }

        private static DBSpecSwapSettings GetOrCreateSettings(BTPlayer player)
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

        private static List<DBSpecSwapUsage> GetRecentUsages(BTPlayer player)
        {
            EnsureDataObjectsRegistered();

            DateTime cutoff = DateTime.UtcNow.AddHours(-24);
            return GameServer.Database.SelectObjects<DBSpecSwapUsage>(
                    DB.Column(nameof(DBSpecSwapUsage.DOLCharacters_ID)).IsEqualTo(player.DBCharacter.ObjectId)
                        .And(DB.Column(nameof(DBSpecSwapUsage.UsedAt)).IsGreaterOrEqualTo(cutoff)))
                .ToList();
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
                GameServer.Database.RegisterDataObject(typeof(DBSpecSwapUsage));
                DataObjectsRegistered = true;
            }
        }

        private static DateTime? GetNextStoneAllowanceResetAt(List<DBSpecSwapUsage> recentUsages, int investedStoneCount, int usedStoneSwaps)
        {
            if (investedStoneCount <= 0 || usedStoneSwaps < investedStoneCount)
                return null;

            DBSpecSwapUsage oldestStoneUsage = recentUsages
                .Where(usage => string.Equals(usage.Source, StoneAllowanceSource, StringComparison.OrdinalIgnoreCase))
                .OrderBy(usage => usage.UsedAt)
                .FirstOrDefault();

            return oldestStoneUsage?.UsedAt.AddHours(24);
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
        public int ThirdSlotRequiredTier { get; set; }
        public string ThirdSlotRequiredTierName { get; set; }
        public bool ThirdSlotUnlocked { get; set; }
        public int InvestedStoneCount { get; set; }
        public int UsedStoneSwapsLast24Hours { get; set; }
        public int RemainingStoneSwaps { get; set; }
        public long GoldFallbackCostCopper { get; set; }
        public string GoldFallbackCostText { get; set; }
        public bool CanAffordGoldFallback { get; set; }
        public DateTime? NextStoneAllowanceResetAt { get; set; }

        public static SpecSwapState Empty()
        {
            return new SpecSwapState
            {
                ActiveSpecSwapId = 1,
                UnlockedSlots = SpecSwapPolicy.DefaultUnlockedSpecSlots,
                MaximumSlots = SpecSwapPolicy.MaximumSpecSlots,
                ThirdSlotRequiredTier = SpecSwapPolicy.ThirdSpecSlotLoyaltyTier,
                ThirdSlotRequiredTierName = "Loyalist III",
                GoldFallbackCostCopper = SpecSwapPolicy.GoldFallbackCostCopper,
                GoldFallbackCostText = Money.GetString(SpecSwapPolicy.GoldFallbackCostCopper)
            };
        }
    }

    public sealed class SpecSwapPayment
    {
        public string Source { get; set; }
        public int FromSpecId { get; set; }
        public int ToSpecId { get; set; }
        public long CostCopper { get; set; }
        public bool GoldSpent { get; set; }
    }
}
