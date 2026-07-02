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

            DBSpecSwapSettings settings = GetOrCreateSettings(player);
            int investedStoneCount = Math.Min(settings.InvestedStoneCount, SpecSwapPolicy.MaximumPermanentStoneUnlocks);
            RealmLoyaltyState loyalty = player.Client == null ? RealmLoyaltyState.Empty() : RealmLoyaltyService.GetState(player.Client);
            bool isLoyalToCurrentRealm = loyalty.IsActive && loyalty.Realm == (int)player.Realm;
            int unlockedSlots = SpecSwapPolicy.GetUnlockedSpecSlots(investedStoneCount, isLoyalToCurrentRealm);

            return new SpecSwapState
            {
                ActiveSpecSwapId = NormalizeSpecSwapId(player.DBCharacter.SpecSwapId),
                UnlockedSlots = unlockedSlots,
                MaximumSlots = SpecSwapPolicy.MaximumSpecSlots,
                InvestedStoneCount = investedStoneCount,
                MaximumPermanentStoneUnlocks = SpecSwapPolicy.MaximumPermanentStoneUnlocks,
                IsRealmLoyalToCurrentRealm = isLoyalToCurrentRealm,
                ThirdSlotUnlocked = unlockedSlots >= SpecSwapPolicy.MaximumSpecSlots,
                ThirdSlotRequiresRealmLoyalty = true,
                RequiredStoneCountForSecondSlot = SpecSwapPolicy.StonesRequiredForSecondSpecSlot,
                RequiredStoneCountForThirdSlot = SpecSwapPolicy.StonesRequiredForThirdSpecSlot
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

            return true;
        }

        public static string BuildSwapPrompt(BTPlayer player, int targetSpecId)
        {
            return $"WARNING: This will bring you back to Character Screen. Are you sure you want to change to spec swap #{targetSpecId}?";
        }

        public static int InvestStone(BTPlayer player, DbInventoryItem item, GameNPC trainer)
        {
            if (player?.DBCharacter == null || !IsSpecSwapStone(item))
                return 0;

            DBSpecSwapSettings settings = GetOrCreateSettings(player);
            if (settings.InvestedStoneCount >= SpecSwapPolicy.MaximumPermanentStoneUnlocks)
            {
                SpecSwapState state = GetState(player);
                string message = state.ThirdSlotUnlocked
                    ? "You have already unlocked every spec swap slot."
                    : "You have already invested enough respec stones. Spec swap #3 becomes available while you are realm loyal.";
                player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
                investedStoneCount = state.InvestedStoneCount,
                maximumPermanentStoneUnlocks = state.MaximumPermanentStoneUnlocks,
                isRealmLoyalToCurrentRealm = state.IsRealmLoyalToCurrentRealm,
                thirdSlotUnlocked = state.ThirdSlotUnlocked,
                thirdSlotRequiresRealmLoyalty = state.ThirdSlotRequiresRealmLoyalty,
                requiredStoneCountForSecondSlot = state.RequiredStoneCountForSecondSlot,
                requiredStoneCountForThirdSlot = state.RequiredStoneCountForThirdSlot
            };
        }

        private static string BuildLockedSlotMessage(SpecSwapState state, int targetSpecId)
        {
            int requiredStoneCount = SpecSwapPolicy.GetRequiredStoneCountForSlot(targetSpecId);
            if (state.InvestedStoneCount < requiredStoneCount)
            {
                string stoneText = requiredStoneCount == 1 ? "1 respec stone" : $"{requiredStoneCount} respec stones";
                return $"Spec swap #{targetSpecId} unlocks after you give a trainer {stoneText} for spec swapping.";
            }

            if (targetSpecId == SpecSwapPolicy.MaximumSpecSlots && !state.IsRealmLoyalToCurrentRealm)
                return "Spec swap #3 requires active realm loyalty to your current realm.";

            return $"Spec swap #{targetSpecId} is locked.";
        }

        private static string BuildStoneInvestedMessage(DbInventoryItem item, SpecSwapState state)
        {
            if (state.InvestedStoneCount == SpecSwapPolicy.StonesRequiredForSecondSpecSlot)
                return $"Your {item.Name} has permanently unlocked spec swap #2.";

            if (state.ThirdSlotUnlocked)
                return $"Your {item.Name} has permanently unlocked spec swap #3.";

            return $"Your {item.Name} has permanently unlocked spec swap #3 for when you are realm loyal.";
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
        public int InvestedStoneCount { get; set; }
        public int MaximumPermanentStoneUnlocks { get; set; }
        public bool IsRealmLoyalToCurrentRealm { get; set; }
        public bool ThirdSlotUnlocked { get; set; }
        public bool ThirdSlotRequiresRealmLoyalty { get; set; }
        public int RequiredStoneCountForSecondSlot { get; set; }
        public int RequiredStoneCountForThirdSlot { get; set; }

        public static SpecSwapState Empty()
        {
            return new SpecSwapState
            {
                ActiveSpecSwapId = 1,
                UnlockedSlots = SpecSwapPolicy.BaseUnlockedSpecSlots,
                MaximumSlots = SpecSwapPolicy.MaximumSpecSlots,
                MaximumPermanentStoneUnlocks = SpecSwapPolicy.MaximumPermanentStoneUnlocks,
                ThirdSlotRequiresRealmLoyalty = true,
                RequiredStoneCountForSecondSlot = SpecSwapPolicy.StonesRequiredForSecondSpecSlot,
                RequiredStoneCountForThirdSlot = SpecSwapPolicy.StonesRequiredForThirdSpecSlot
            };
        }
    }
}
