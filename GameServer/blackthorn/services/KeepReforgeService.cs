using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.GS.Scripts;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
    public enum KeepReforgeOrderStatus
    {
        AwaitingMaterials = 1,
        ReadyForCrafter = 2,
        InProgress = 3,
        Complete = 4,
        Captured = 5,
        Ransomed = 6,
        Spoiled = 7,
        Cancelled = 8,
        Failed = 9,
        Claimed = 10,
    }

    public sealed class KeepReforgeStatLine
    {
        public int property { get; set; }
        public int value { get; set; }
    }

    public sealed class KeepReforgeValidationResult
    {
        public bool success { get; set; }
        public string error { get; set; }
        public double finalUtility { get; set; }
        public int lineCount { get; set; }
        public List<KeepReforgeStatLine> stats { get; set; } = new();
    }

    public sealed class KeepReforgeIntel
    {
        public int activeOrderCount { get; set; }
        public int awaitingMaterialCount { get; set; }
        public int awaitingCrafterCount { get; set; }
        public int inProgressCount { get; set; }
        public int completeCount { get; set; }
        public int capturedCount { get; set; }
        public int completionSoonCount { get; set; }
        public int nextCompletionSeconds { get; set; }
    }

    public static class KeepReforgeService
    {
        public const int MaxLines = 10;
        public const int NearbyKeepRadius = 4500;
        public const int ReforgeHours = 4;
        public const int CrafterBountyReward = 250;
        private const string StoredItemOwnerPrefix = "keep_reforge:";
        private const string LocalResourceOwnerPrefix = "keep_reforge_resource:";
        public const string SharedResourceMarker = "keep_reforge_resource";

        public static bool IsEnabled => Properties.ENABLE_KEEP_REFORGE;

        public static string GetLocalResourceMarker(int keepId)
        {
            return $"{LocalResourceOwnerPrefix}{keepId}";
        }

        public static bool IsKeepReforgeResource(DbInventoryItem item)
        {
            return item != null
                && !string.IsNullOrWhiteSpace(item.Creator)
                && (string.Equals(item.Creator, SharedResourceMarker, StringComparison.Ordinal)
                    || item.Creator.StartsWith(LocalResourceOwnerPrefix, StringComparison.Ordinal));
        }

        public static string BuildCrafterSignature(DbKeepReforgeOrder order)
        {
            if (order == null)
                return string.Empty;

            return string.IsNullOrWhiteSpace(order.CrafterName)
                ? $"Reforged at {order.KeepName}"
                : $"Reforged at {order.KeepName} by {order.CrafterName}";
        }

        public static AbstractGameKeep GetNearbyFriendlyKeep(GamePlayer player)
        {
            if (player == null)
                return null;

            AbstractGameKeep keep = GameServer.KeepManager.GetClosestKeepToSpot(
                player.CurrentRegionID,
                player.X,
                player.Y,
                player.Z,
                NearbyKeepRadius);

            if (keep == null || keep.Realm != player.Realm)
                return null;

            return keep;
        }

        public static IEnumerable<DbInventoryItem> GetEligibleInventoryItems(GamePlayer player)
        {
            if (player?.Inventory == null)
                return Enumerable.Empty<DbInventoryItem>();

            return player.Inventory
                .GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                .Where(item => item != null && IsEligibleItem(item, out _))
                .OrderBy(item => item.SlotPosition);
        }

        public static bool IsEligibleItem(DbInventoryItem item, out string error)
        {
            error = null;
            if (item == null)
            {
                error = "No item selected";
                return false;
            }

            if (item.Count > 1 || item.IsStackable)
            {
                error = "Stacked items cannot be reforged";
                return false;
            }

            if (!(GlobalConstants.IsWeapon(item.Object_Type)
                || GlobalConstants.IsArmor(item.Object_Type)
                || GlobalConstants.IsInstrument(item.Object_Type)
                || IsJewelry(item)))
            {
                error = "That item type cannot be reforged";
                return false;
            }

            if (GetItemUtility(item) <= 0)
            {
                error = "That item has no utility to rebuild";
                return false;
            }

            return true;
        }

        public static KeepReforgeValidationResult ValidateStats(DbInventoryItem item, IEnumerable<KeepReforgeStatLine> requestedStats)
        {
            if (!IsEligibleItem(item, out string itemError))
                return Error(itemError);

            List<KeepReforgeStatLine> stats = (requestedStats ?? Enumerable.Empty<KeepReforgeStatLine>())
                .Where(line => line != null && line.property > 0 && line.value > 0)
                .GroupBy(line => line.property)
                .Select(group => new KeepReforgeStatLine
                {
                    property = group.Key,
                    value = group.Sum(line => Math.Max(0, line.value))
                })
                .OrderBy(line => line.property)
                .ToList();

            if (stats.Count == 0)
                return Error("Choose at least one stat line");

            if (stats.Count > MaxLines)
                return Error($"Choose {MaxLines} stat lines or fewer");

            foreach (KeepReforgeStatLine line in stats)
            {
                if (!IsAllowedProperty((eProperty)line.property))
                    return Error($"{SkillBase.GetPropertyName((eProperty)line.property)} cannot be used for keep reforging");

                int cap = GetLineCap((eProperty)line.property, item.Level);
                if (line.value > cap)
                    return Error($"{SkillBase.GetPropertyName((eProperty)line.property)} is capped at {cap} on this item");
            }

            double originalUtility = GetItemUtility(item);
            double finalUtility = stats.Sum(line => GetUtility((eProperty)line.property, line.value));
            if (finalUtility > originalUtility + 0.01)
                return Error($"The requested stats use {finalUtility:0.00} utility, but the item only has {originalUtility:0.00}");

            return new KeepReforgeValidationResult
            {
                success = true,
                finalUtility = Math.Round(finalUtility, 2),
                lineCount = stats.Count,
                stats = stats,
            };
        }

        public static DbKeepReforgeOrder CreateOrder(BTPlayer player, string itemObjectId, IEnumerable<KeepReforgeStatLine> stats, out string error)
        {
            error = null;
            if (!IsEnabled)
            {
                error = "Keep reforging is not enabled.";
                return null;
            }

            AbstractGameKeep keep = GetNearbyFriendlyKeep(player);
            if (keep == null)
            {
                error = "Stand near a friendly keep lord to begin a reforge";
                return null;
            }

            DbInventoryItem item = player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                .FirstOrDefault(inventoryItem => inventoryItem?.ObjectId == itemObjectId);
            if (item == null)
            {
                error = "The selected item must be in your backpack";
                return null;
            }

            KeepReforgeValidationResult validation = ValidateStats(item, stats);
            if (!validation.success)
            {
                error = validation.error;
                return null;
            }

            eCraftingSkill craftSkill = GetRequiredCraftSkill(item);
            DbItemTemplate material = GetRequiredMaterial(player.Realm, craftSkill, item.Level);
            if (material == null)
            {
                error = "No local material template exists for this reforge";
                return null;
            }

            string orderId = Guid.NewGuid().ToString("N");
            int originalSlot = item.SlotPosition;

            if (!player.Inventory.RemoveItemWithoutDbDeletion(item))
            {
                error = "Could not remove the item from your backpack";
                return null;
            }

            item.OwnerID = StoredItemOwnerPrefix + orderId;
            item.SlotPosition = 0;
            item.Dirty = true;
            GameServer.Database.SaveObject(item);
            player.Out.SendInventorySlotsUpdate([(eInventorySlot)originalSlot]);

            DbKeepReforgeOrder order = new()
            {
                OrderId = orderId,
                KeepId = keep.KeepID,
                KeepName = keep.Name,
                Realm = (int)player.Realm,
                OwnerPlayerId = player.ObjectId,
                OwnerName = player.Name,
                OwnerAccountName = player.Client?.Account?.Name,
                ItemObjectId = item.ObjectId,
                ItemName = item.Name,
                ItemLevel = item.Level,
                ItemModel = item.Model,
                ItemObjectType = item.Object_Type,
                ItemType = item.Item_Type,
                OriginalUtility = Math.Round(GetItemUtility(item), 2),
                FinalUtility = validation.finalUtility,
                RequiredCraftSkill = (int)craftSkill,
                RequiredMaterialId = material.Id_nb,
                RequiredMaterialName = material.Name,
                MaterialsRequired = GetRequiredMaterialCount(item, validation),
                MaterialsDeposited = 0,
                Status = (int)KeepReforgeOrderStatus.AwaitingMaterials,
                RequestedStatsJson = JsonConvert.SerializeObject(validation.stats),
                CreatedAt = DateTime.UtcNow,
            };

            GameServer.Database.AddObject(order);
            SpawnLocalResourcesForOrder(keep, craftSkill, item.Level, order.MaterialsRequired);
            player.Out.SendMessage($"{order.MaterialsRequired} keep reforge {order.RequiredMaterialName} are needed. Fresh resource nodes have appeared around {keep.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return order;
        }

        public static DbKeepReforgeOrder CreateDraftFromTurnIn(BTPlayer player, GuardLord lord, GameInventoryItem item, out string error)
        {
            error = null;
            if (!IsEnabled)
            {
                error = "Keep reforging is not enabled.";
                return null;
            }

            if (player == null || lord?.Component?.Keep == null || item == null)
            {
                error = "Invalid reforge turn-in";
                return null;
            }

            if (lord.Component.Keep.Realm != player.Realm)
            {
                error = "This keep will not reforge items for your realm";
                return null;
            }

            List<KeepReforgeStatLine> currentStats = GetCurrentStatLines(item)
                .Take(MaxLines)
                .ToList();

            return CreateOrder(player, item.ObjectId, currentStats, out error);
        }

        public static bool DepositMaterials(BTPlayer player, string orderId, out string error)
        {
            error = null;
            if (!IsEnabled)
            {
                error = "Keep reforging is not enabled.";
                return false;
            }

            DbKeepReforgeOrder order = GetOrder(orderId);
            if (!CanUseOrderAtCurrentKeep(player, order, out error))
                return false;

            if (order.Status is not (int)KeepReforgeOrderStatus.AwaitingMaterials and not (int)KeepReforgeOrderStatus.ReadyForCrafter)
            {
                error = "That order is not waiting for materials";
                return false;
            }

            int needed = order.MaterialsRequired - order.MaterialsDeposited;
            if (needed <= 0)
            {
                order.Status = (int)KeepReforgeOrderStatus.ReadyForCrafter;
                GameServer.Database.SaveObject(order);
                return true;
            }

            List<DbInventoryItem> matching = player.Inventory
                .GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                .Where(item => item != null
                    && item.Id_nb == order.RequiredMaterialId
                    && IsKeepReforgeResource(item))
                .ToList();

            int available = matching.Sum(item => Math.Max(1, item.Count));
            int toTake = Math.Min(needed, available);
            if (toTake <= 0)
            {
                error = $"You need {needed} {order.RequiredMaterialName} gathered from keep reforge resource nodes";
                return false;
            }

            int remaining = toTake;
            foreach (DbInventoryItem item in matching)
            {
                if (remaining <= 0)
                    break;

                int count = Math.Max(1, item.Count);
                int take = Math.Min(remaining, count);
                if (take >= count)
                    player.Inventory.RemoveItem(item);
                else
                    player.Inventory.RemoveCountFromStack(item, take);

                remaining -= take;
            }

            order.MaterialsDeposited += toTake;
            if (order.MaterialsDeposited >= order.MaterialsRequired)
                order.Status = (int)KeepReforgeOrderStatus.ReadyForCrafter;

            GameServer.Database.SaveObject(order);
            return true;
        }

        public static bool UpdateStats(BTPlayer player, string orderId, IEnumerable<KeepReforgeStatLine> stats, out string error)
        {
            error = null;
            if (!IsEnabled)
            {
                error = "Keep reforging is not enabled.";
                return false;
            }

            DbKeepReforgeOrder order = GetOrder(orderId);
            if (order == null || order.OwnerPlayerId != player.ObjectId)
            {
                error = "That is not your reforge order";
                return false;
            }

            if (order.Status != (int)KeepReforgeOrderStatus.AwaitingMaterials
                && order.Status != (int)KeepReforgeOrderStatus.ReadyForCrafter)
            {
                error = "Stats can only be changed before the reforge starts";
                return false;
            }

            DbInventoryItem item = GetStoredItem(order);
            KeepReforgeValidationResult validation = ValidateStats(item, stats);
            if (!validation.success)
            {
                error = validation.error;
                return false;
            }

            int previousRequirement = order.MaterialsRequired;
            order.FinalUtility = validation.finalUtility;
            order.RequestedStatsJson = JsonConvert.SerializeObject(validation.stats);
            order.MaterialsRequired = GetRequiredMaterialCount(item, validation);
            if (order.MaterialsDeposited < order.MaterialsRequired)
                order.Status = (int)KeepReforgeOrderStatus.AwaitingMaterials;
            GameServer.Database.SaveObject(order);

            if (order.MaterialsRequired > previousRequirement)
            {
                AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(order.KeepId);
                if (keep != null)
                    SpawnLocalResourcesForOrder(keep, (eCraftingSkill)order.RequiredCraftSkill, order.ItemLevel, order.MaterialsRequired - previousRequirement);
            }

            return true;
        }

        public static bool StartCraft(BTPlayer player, string orderId, out string error)
        {
            error = null;
            if (!IsEnabled)
            {
                error = "Keep reforging is not enabled.";
                return false;
            }

            DbKeepReforgeOrder order = GetOrder(orderId);
            if (!CanUseOrderAtCurrentKeep(player, order, out error))
                return false;

            if (order.Status != (int)KeepReforgeOrderStatus.ReadyForCrafter)
            {
                error = "That order still needs local materials";
                return false;
            }

            eCraftingSkill requiredSkill = (eCraftingSkill)order.RequiredCraftSkill;
            int requiredSkillValue = Math.Max(1, order.ItemLevel * 20);
            if (player.GetCraftingSkillValue(requiredSkill) < requiredSkillValue)
            {
                error = $"You need {requiredSkillValue} {CraftingMgr.GetSkillFriendlyName(requiredSkill)} to start this reforge";
                return false;
            }

            order.Status = (int)KeepReforgeOrderStatus.InProgress;
            order.CrafterPlayerId = player.ObjectId;
            order.CrafterName = player.Name;
            order.StartedAt = DateTime.UtcNow;
            order.CompletesAt = DateTime.UtcNow.AddHours(ReforgeHours);
            GameServer.Database.SaveObject(order);

            player.Out.SendMessage($"You bind the keep reforge materials into {order.ItemName}. The keep forge will finish the work in {ReforgeHours} hours if the keep holds.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            if (!string.Equals(order.OwnerPlayerId, player.ObjectId, StringComparison.Ordinal))
            {
                player.GainBountyPoints(CrafterBountyReward, false, false, true);
                player.Out.SendMessage($"You earn {CrafterBountyReward} bounty points for starting {order.OwnerName}'s keep reforge.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            return true;
        }

        public static bool Claim(BTPlayer player, string orderId, out string error)
        {
            error = null;
            if (!IsEnabled)
            {
                error = "Keep reforging is not enabled.";
                return false;
            }

            DbKeepReforgeOrder order = GetOrder(orderId);
            RefreshOrderStatus(order);

            if (order == null || order.OwnerPlayerId != player.ObjectId)
            {
                error = "That is not your reforge order";
                return false;
            }

            if (order.Status != (int)KeepReforgeOrderStatus.Complete)
            {
                error = "That reforge is not complete";
                return false;
            }

            DbInventoryItem item = GetStoredItem(order);
            if (item == null)
            {
                error = "The stored item could not be found";
                return false;
            }

            ApplyStats(item, JsonConvert.DeserializeObject<List<KeepReforgeStatLine>>(order.RequestedStatsJson) ?? []);
            item.Creator = BuildCrafterSignature(order);

            if (!player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, item))
            {
                item.OwnerID = StoredItemOwnerPrefix + order.OrderId;
                item.SlotPosition = 0;
                GameServer.Database.SaveObject(item);
                error = "Your backpack is full";
                return false;
            }

            order.Status = (int)KeepReforgeOrderStatus.Claimed;
            GameServer.Database.SaveObject(order);
            player.Out.SendMessage($"{item.Name} has been reforged and returned to you.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return true;
        }

        public static KeepReforgeIntel GetIntelForKeep(AbstractGameKeep keep)
        {
            if (!IsEnabled || keep == null)
                return new KeepReforgeIntel();

            List<int> intelStatuses =
            [
                (int)KeepReforgeOrderStatus.AwaitingMaterials,
                (int)KeepReforgeOrderStatus.ReadyForCrafter,
                (int)KeepReforgeOrderStatus.InProgress,
                (int)KeepReforgeOrderStatus.Complete,
                (int)KeepReforgeOrderStatus.Captured,
            ];

            List<DbKeepReforgeOrder> orders = GameServer.Database
                .SelectObjects<DbKeepReforgeOrder>(DB.Column(nameof(DbKeepReforgeOrder.KeepId)).IsEqualTo((int)keep.KeepID))
                .Where(order => order.Realm == (int)keep.Realm && intelStatuses.Contains(order.Status))
                .ToList();

            foreach (DbKeepReforgeOrder order in orders)
                RefreshOrderStatus(order);

            DateTime now = DateTime.UtcNow;
            DateTime soonCutoff = now.AddMinutes(30);
            List<DbKeepReforgeOrder> inProgress = orders
                .Where(order => order.Status == (int)KeepReforgeOrderStatus.InProgress)
                .ToList();

            DateTime nextCompletion = inProgress
                .Where(order => order.CompletesAt > now)
                .Select(order => order.CompletesAt)
                .DefaultIfEmpty(DateTime.MinValue)
                .Min();

            return new KeepReforgeIntel
            {
                activeOrderCount = orders.Count,
                awaitingMaterialCount = orders.Count(order => order.Status == (int)KeepReforgeOrderStatus.AwaitingMaterials),
                awaitingCrafterCount = orders.Count(order => order.Status == (int)KeepReforgeOrderStatus.ReadyForCrafter),
                inProgressCount = inProgress.Count,
                completeCount = orders.Count(order => order.Status == (int)KeepReforgeOrderStatus.Complete),
                capturedCount = orders.Count(order => order.Status == (int)KeepReforgeOrderStatus.Captured),
                completionSoonCount = inProgress.Count(order => order.CompletesAt > now && order.CompletesAt <= soonCutoff),
                nextCompletionSeconds = nextCompletion == DateTime.MinValue ? 0 : Math.Max(0, (int)(nextCompletion - now).TotalSeconds),
            };
        }

        public static bool Cancel(BTPlayer player, string orderId, out string error)
        {
            error = null;
            if (!IsEnabled)
            {
                error = "Keep reforging is not enabled.";
                return false;
            }

            DbKeepReforgeOrder order = GetOrder(orderId);
            if (order == null || order.OwnerPlayerId != player.ObjectId)
            {
                error = "That is not your reforge order";
                return false;
            }

            if (order.Status != (int)KeepReforgeOrderStatus.AwaitingMaterials
                && order.Status != (int)KeepReforgeOrderStatus.ReadyForCrafter)
            {
                error = "Only unstarted reforges can be cancelled";
                return false;
            }

            DbInventoryItem item = GetStoredItem(order);
            if (item == null)
            {
                error = "The stored item could not be found";
                return false;
            }

            if (!player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, item))
            {
                item.OwnerID = StoredItemOwnerPrefix + order.OrderId;
                item.SlotPosition = 0;
                GameServer.Database.SaveObject(item);
                error = "Your backpack is full";
                return false;
            }

            order.Status = (int)KeepReforgeOrderStatus.Cancelled;
            GameServer.Database.SaveObject(order);
            return true;
        }

        public static void HandleKeepCaptured(AbstractGameKeep keep, eRealm capturedByRealm)
        {
            if (!IsEnabled || keep == null)
                return;

            List<DbKeepReforgeOrder> orders = GameServer.Database
                .SelectObjects<DbKeepReforgeOrder>(DB.Column(nameof(DbKeepReforgeOrder.KeepId)).IsEqualTo((int)keep.KeepID))
                .Where(order => order.Status == (int)KeepReforgeOrderStatus.InProgress)
                .ToList();

            foreach (DbKeepReforgeOrder order in orders)
            {
                order.Status = (int)KeepReforgeOrderStatus.Captured;
                order.CapturedAt = DateTime.UtcNow;
                order.CapturedByRealm = (int)capturedByRealm;
                GameServer.Database.SaveObject(order);
            }
        }

        public static List<DbKeepReforgeOrder> GetVisibleOrders(BTPlayer player)
        {
            if (!IsEnabled || player == null)
                return new List<DbKeepReforgeOrder>();

            AbstractGameKeep keep = GetNearbyFriendlyKeep(player);
            int keepId = keep?.KeepID ?? 0;
            List<int> activeStatuses =
            [
                (int)KeepReforgeOrderStatus.AwaitingMaterials,
                (int)KeepReforgeOrderStatus.ReadyForCrafter,
                (int)KeepReforgeOrderStatus.InProgress,
                (int)KeepReforgeOrderStatus.Complete,
                (int)KeepReforgeOrderStatus.Captured,
            ];

            List<DbKeepReforgeOrder> orders = GameServer.Database
                .SelectObjects<DbKeepReforgeOrder>(DB.Column(nameof(DbKeepReforgeOrder.Status)).IsIn(activeStatuses))
                .Where(order => order.OwnerPlayerId == player.ObjectId || (keepId > 0 && order.KeepId == keepId && order.Realm == (int)player.Realm))
                .OrderByDescending(order => order.CreatedAt)
                .Take(40)
                .ToList();

            foreach (DbKeepReforgeOrder order in orders)
                RefreshOrderStatus(order);

            return orders;
        }

        public static List<KeepReforgeStatLine> GetCurrentStatLines(DbInventoryItem item)
        {
            List<KeepReforgeStatLine> stats = new();
            AddLine(item.Bonus1Type, item.Bonus1);
            AddLine(item.Bonus2Type, item.Bonus2);
            AddLine(item.Bonus3Type, item.Bonus3);
            AddLine(item.Bonus4Type, item.Bonus4);
            AddLine(item.Bonus5Type, item.Bonus5);
            AddLine(item.Bonus6Type, item.Bonus6);
            AddLine(item.Bonus7Type, item.Bonus7);
            AddLine(item.Bonus8Type, item.Bonus8);
            AddLine(item.Bonus9Type, item.Bonus9);
            AddLine(item.Bonus10Type, item.Bonus10);
            return stats;

            void AddLine(int property, int value)
            {
                if (property > 0 && value > 0 && IsAllowedProperty((eProperty)property))
                    stats.Add(new KeepReforgeStatLine { property = property, value = value });
            }
        }

        public static double GetUtility(eProperty property, int value)
        {
            if (property is eProperty.Undefined || value <= 0)
                return 0;

            if (property is (>= eProperty.Stat_First and <= eProperty.Stat_Last) or eProperty.Acuity)
                return value * 0.6667;

            if (property is >= eProperty.Resist_First and <= eProperty.Resist_Last)
                return value * 2.0;

            if (property is >= eProperty.Skill_First and <= eProperty.Skill_Last)
                return value * 5.0;

            return property switch
            {
                eProperty.MaxMana => value * 2.0,
                eProperty.MaxHealth => value * 0.25,
                eProperty.AllMagicSkills or
                eProperty.AllMeleeWeaponSkills or
                eProperty.AllDualWieldingSkills or
                eProperty.AllArcherySkills or
                eProperty.AllSkills => value * 5.0,
                _ => 0,
            };
        }

        private static KeepReforgeValidationResult Error(string error)
        {
            return new KeepReforgeValidationResult { success = false, error = error };
        }

        private static double GetItemUtility(DbInventoryItem item)
        {
            if (item == null)
                return 0;

            if (item.Utility > 0)
                return item.Utility;

            return new GameInventoryItem(item).GetTotalUtility();
        }

        private static bool IsJewelry(DbInventoryItem item)
        {
            return item.Object_Type == (int)eObjectType.Magical
                || item.Item_Type is >= 23 and <= 26;
        }

        private static bool IsAllowedProperty(eProperty property)
        {
            return property is (>= eProperty.Stat_First and <= eProperty.Stat_Last)
                or eProperty.Acuity
                or eProperty.MaxMana
                or eProperty.MaxHealth
                || property is >= eProperty.Resist_First and <= eProperty.Resist_Last
                || property is >= eProperty.Skill_First and <= eProperty.Skill_Last
                || property is eProperty.AllMagicSkills
                    or eProperty.AllMeleeWeaponSkills
                    or eProperty.AllDualWieldingSkills
                    or eProperty.AllArcherySkills
                    or eProperty.AllSkills;
        }

        private static int GetLineCap(eProperty property, int itemLevel)
        {
            int level = Math.Clamp(itemLevel, 1, 50);
            if (property is (>= eProperty.Stat_First and <= eProperty.Stat_Last) or eProperty.Acuity)
                return Math.Min(75, Math.Max(3, (int)Math.Round(level * 1.5)));
            if (property is >= eProperty.Resist_First and <= eProperty.Resist_Last)
                return Math.Min(26, Math.Max(1, (int)Math.Ceiling(level / 2.0)));
            if (property is >= eProperty.Skill_First and <= eProperty.Skill_Last
                || property is eProperty.AllMagicSkills or eProperty.AllMeleeWeaponSkills or eProperty.AllDualWieldingSkills or eProperty.AllArcherySkills or eProperty.AllSkills)
                return Math.Min(11, Math.Max(1, (int)Math.Ceiling(level / 5.0)));
            if (property == eProperty.MaxHealth)
                return Math.Min(200, Math.Max(4, level * 4));
            if (property == eProperty.MaxMana)
                return Math.Min(50, Math.Max(1, level));
            return 1;
        }

        private static eCraftingSkill GetRequiredCraftSkill(DbInventoryItem item)
        {
            eCraftingSkill skill = CraftingMgr.GetCraftingSkill(item);
            if (skill is eCraftingSkill.WeaponCrafting or eCraftingSkill.ArmorCrafting or eCraftingSkill.Tailoring or eCraftingSkill.Fletching)
                return skill;

            return eCraftingSkill.SpellCrafting;
        }

        private static DbItemTemplate GetRequiredMaterial(eRealm realm, eCraftingSkill craftSkill, int itemLevel)
        {
            SalvageMaterialType materialType = craftSkill switch
            {
                eCraftingSkill.Fletching => SalvageMaterialType.Wood,
                eCraftingSkill.LeatherCrafting => SalvageMaterialType.Leather,
                eCraftingSkill.Tailoring => SalvageMaterialType.Cloth,
                eCraftingSkill.SpellCrafting => SalvageMaterialType.Cloth,
                _ => SalvageMaterialType.Metal,
            };

            int tier = Math.Clamp((itemLevel - 1) / 5, 0, 9);
            string id = EnhancementManager.SALVAGE_MATERIALS
                .Where(material => material.Realm == realm && material.Type == materialType && material.Tier == tier)
                .Select(material => material.Id_nb)
                .FirstOrDefault();

            return string.IsNullOrEmpty(id) ? null : StartDbCache.GetItemTemplate(id);
        }

        private static void SpawnLocalResourcesForOrder(AbstractGameKeep keep, eCraftingSkill craftSkill, int itemLevel, int materialsRequired)
        {
            ResourceGatheringKind kind = craftSkill switch
            {
                eCraftingSkill.Fletching or eCraftingSkill.WoodWorking => ResourceGatheringKind.Wood,
                eCraftingSkill.LeatherCrafting => ResourceGatheringKind.Leather,
                eCraftingSkill.Tailoring or eCraftingSkill.SpellCrafting or eCraftingSkill.ClothWorking => ResourceGatheringKind.Herb,
                _ => ResourceGatheringKind.Ore,
            };

            int tier = Math.Clamp((itemLevel - 1) / 5, 0, 9);
            int nodeCount = Math.Clamp((int)Math.Ceiling(materialsRequired / 2.0), 4, 12);
            ResourceGatheringSpawner.SpawnForKeepReforge(keep, kind, tier, nodeCount);
        }

        private static int GetRequiredMaterialCount(DbInventoryItem item, KeepReforgeValidationResult validation)
        {
            return Math.Max(4, (int)Math.Ceiling(validation.finalUtility / 10.0) + validation.lineCount);
        }

        private static bool CanUseOrderAtCurrentKeep(BTPlayer player, DbKeepReforgeOrder order, out string error)
        {
            error = null;
            if (order == null)
            {
                error = "Reforge order not found";
                return false;
            }

            AbstractGameKeep keep = GetNearbyFriendlyKeep(player);
            if (keep == null || keep.KeepID != order.KeepId)
            {
                error = $"You must be at {order.KeepName} to work on this reforge";
                return false;
            }

            return true;
        }

        private static DbKeepReforgeOrder GetOrder(string orderId)
        {
            if (string.IsNullOrWhiteSpace(orderId))
                return null;

            return GameServer.Database.FindObjectByKey<DbKeepReforgeOrder>(orderId);
        }

        private static DbInventoryItem GetStoredItem(DbKeepReforgeOrder order)
        {
            if (order == null)
                return null;

            DbInventoryItem item = GameServer.Database.FindObjectByKey<DbInventoryItem>(order.ItemObjectId);
            if (item == null || item.OwnerID != StoredItemOwnerPrefix + order.OrderId)
                return null;

            return item;
        }

        private static void ApplyStats(DbInventoryItem item, List<KeepReforgeStatLine> stats)
        {
            int[] properties = new int[10];
            int[] values = new int[10];
            for (int i = 0; i < Math.Min(MaxLines, stats.Count); i++)
            {
                properties[i] = stats[i].property;
                values[i] = stats[i].value;
            }

            item.Bonus1Type = properties[0]; item.Bonus1 = values[0];
            item.Bonus2Type = properties[1]; item.Bonus2 = values[1];
            item.Bonus3Type = properties[2]; item.Bonus3 = values[2];
            item.Bonus4Type = properties[3]; item.Bonus4 = values[3];
            item.Bonus5Type = properties[4]; item.Bonus5 = values[4];
            item.Bonus6Type = properties[5]; item.Bonus6 = values[5];
            item.Bonus7Type = properties[6]; item.Bonus7 = values[6];
            item.Bonus8Type = properties[7]; item.Bonus8 = values[7];
            item.Bonus9Type = properties[8]; item.Bonus9 = values[8];
            item.Bonus10Type = properties[9]; item.Bonus10 = values[9];
            item.Utility = Math.Round(stats.Sum(line => GetUtility((eProperty)line.property, line.value)), 2);
            item.Dirty = true;
            GameServer.Database.SaveObject(item);
        }

        private static void RefreshOrderStatus(DbKeepReforgeOrder order)
        {
            if (order == null || order.Status != (int)KeepReforgeOrderStatus.InProgress)
                return;

            if (order.CompletesAt <= DateTime.UtcNow)
            {
                order.Status = (int)KeepReforgeOrderStatus.Complete;
                GameServer.Database.SaveObject(order);
            }
        }
    }
}
