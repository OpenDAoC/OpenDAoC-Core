using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.GS.Services;
using DOL.GS.Scripts;
using DOL.GS.SalvageCalc;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;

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
        Initiating = 11,
    }

    public sealed class KeepReforgeStatLine
    {
        public int property { get; set; }
        public int value { get; set; }
        public bool locked { get; set; }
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
        public bool enemyRelicEmpowered { get; set; }
        public double speedMultiplier { get; set; } = 1.0;
    }

    public sealed class FrontierResourceInfo
    {
        public eRealm realm { get; set; }
        public string templateId { get; set; }
        public string name { get; set; }
        public int model { get; set; }
        public int itemModel { get; set; }
    }

    public sealed class FrontierResourceCounts
    {
        public int albion { get; set; }
        public int midgard { get; set; }
        public int hibernia { get; set; }
        public int total => albion + midgard + hibernia;
    }

    public sealed class FrontierResourceTaskState
    {
        public string taskType { get; set; }
        public string locationName { get; set; }
        public int locationId { get; set; }
        public int current { get; set; }
        public int target { get; set; } = 5;
        public DateTime startedAt { get; set; }
        public DateTime completedAt { get; set; }
    }

    public static class KeepReforgeService
    {
        public const int MaxLines = 10;
        public const int NearbyKeepRadius = 4500;
        public const int ActiveReforgeHours = 8;
        public const int InactiveReforgeHours = 16;
        public const int ReforgeHours = ActiveReforgeHours;
        public const int CrafterBountyReward = 500;
        public const int CrafterSkillReward = 5;
        public const int InitiationSeconds = 10;
        public const int FrontierResourceCarryCap = 5;
        public const int RealmResourcesPerSet = 5;
        public const int FeedBlocksRequired = 0;
        public const int ResourceTimeReductionSeconds = 15 * 60;
        public const int ResourceContributionPoints = 5;
        public const int PriorityContractCostBp = 1000;
        public const int PriorityContractHours = 24;
        private const string StoredItemOwnerPrefix = "keep_reforge:";
        private const string LocalResourceOwnerPrefix = "keep_reforge_resource:";
        public const string SharedResourceMarker = "keep_reforge_resource";
        private const string GatherResourceCreator = "frontier_supply_resource";
        private const string StorageTypeKeep = "keep";
        private const string StorageTypeCamp = "camp";
        private const string InitiationTimerProperty = "BLACKTHORN_KEEP_REFORGE_INITIATION";
        private const string ResourceTaskProgressKey = "FrontierResourceDelivery";
        private const string FrontierResourceDescription = "These frontier-won supplies are pledged to the keep forge. Use this resource at a keep lord to reforge an item.";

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

        public static FrontierResourceInfo GetFrontierResourceInfo(eRealm realm)
        {
            return realm switch
            {
                eRealm.Midgard => new FrontierResourceInfo { realm = eRealm.Midgard, templateId = "frontier_runic_ore", name = "Runic Ore", model = 3544, itemModel = 514 },
                eRealm.Hibernia => new FrontierResourceInfo { realm = eRealm.Hibernia, templateId = "frontier_verdant_fiber", name = "Verdant Fiber", model = 1602, itemModel = 535 },
                _ => new FrontierResourceInfo { realm = eRealm.Albion, templateId = "frontier_highland_lumber", name = "Highland Lumber", model = 3479, itemModel = 520 },
            };
        }

        public static string GetOrderStatusDisplayName(KeepReforgeOrderStatus status)
        {
            return status switch
            {
                KeepReforgeOrderStatus.AwaitingMaterials => "awaiting resources",
                KeepReforgeOrderStatus.ReadyForCrafter => "awaiting crafter",
                _ => status.ToString(),
            };
        }

        public static int GetReforgeDurationHours(AbstractGameKeep keep, eRealm realm)
        {
            int hours = IsActiveReforgeKeep(keep) ? ActiveReforgeHours : InactiveReforgeHours;
            if (realm is eRealm.Albion or eRealm.Midgard or eRealm.Hibernia
                && RelicMgr.RealmHoldsEnemyMountedRelic(realm))
                hours /= 2;

            return Math.Max(1, hours);
        }

        public static bool IsFrontierResource(DbInventoryItem item)
        {
            if (item == null)
                return false;

            return string.Equals(item.Id_nb, GetFrontierResourceInfo(eRealm.Albion).templateId, StringComparison.Ordinal)
                || string.Equals(item.Id_nb, GetFrontierResourceInfo(eRealm.Midgard).templateId, StringComparison.Ordinal)
                || string.Equals(item.Id_nb, GetFrontierResourceInfo(eRealm.Hibernia).templateId, StringComparison.Ordinal);
        }

        public static eRealm GetFrontierResourceRealm(DbInventoryItem item)
        {
            if (item == null)
                return eRealm.None;

            if (string.Equals(item.Id_nb, GetFrontierResourceInfo(eRealm.Midgard).templateId, StringComparison.Ordinal))
                return eRealm.Midgard;
            if (string.Equals(item.Id_nb, GetFrontierResourceInfo(eRealm.Hibernia).templateId, StringComparison.Ordinal))
                return eRealm.Hibernia;
            if (string.Equals(item.Id_nb, GetFrontierResourceInfo(eRealm.Albion).templateId, StringComparison.Ordinal))
                return eRealm.Albion;

            return eRealm.None;
        }

        public static DbItemTemplate EnsureFrontierResourceTemplate(eRealm realm)
        {
            FrontierResourceInfo info = GetFrontierResourceInfo(realm);
            DbItemTemplate existing = StartDbCache.GetItemTemplate(info.templateId)
                ?? GameServer.Database.FindObjectByKey<DbItemTemplate>(info.templateId);
            if (existing != null)
            {
                bool changed = false;

                void UpdateIfNeeded<T>(T current, T expected, Action<T> apply)
                {
                    if (EqualityComparer<T>.Default.Equals(current, expected))
                        return;

                    existing.AllowUpdate = true;
                    apply(expected);
                    changed = true;
                }

                UpdateIfNeeded(existing.Model, info.itemModel, value => existing.Model = value);
                UpdateIfNeeded(existing.MaxCount, FrontierResourceCarryCap, value => existing.MaxCount = value);
                UpdateIfNeeded(existing.PackSize, 1, value => existing.PackSize = value);
                UpdateIfNeeded(existing.Object_Type, (int)eObjectType.GenericItem, value => existing.Object_Type = value);
                UpdateIfNeeded(existing.Item_Type, (int)eInventorySlot.FirstBackpack, value => existing.Item_Type = value);
                UpdateIfNeeded(existing.Realm, (int)info.realm, value => existing.Realm = value);
                UpdateIfNeeded(existing.Description ?? string.Empty, FrontierResourceDescription, value => existing.Description = value);

                if (changed)
                    GameServer.Database.SaveObject(existing);

                return existing;
            }

            DbItemTemplate item = new()
            {
                AllowUpdate = true,
                Id_nb = info.templateId,
                Name = info.name,
                Level = 1,
                Model = info.itemModel,
                MaxCount = FrontierResourceCarryCap,
                PackSize = 1,
                Object_Type = (int)eObjectType.GenericItem,
                Item_Type = (int)eInventorySlot.FirstBackpack,
                Weight = 1,
                Quality = 100,
                Price = 0,
                IsDropable = true,
                IsPickable = true,
                IsTradable = true,
                Realm = (int)info.realm,
                Description = FrontierResourceDescription,
            };

            GameServer.Database.AddObject(item);
            return item;
        }

        public static int CountCarriedFrontierResources(GamePlayer player)
        {
            if (player?.Inventory == null)
                return 0;

            int count = 0;
            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (IsFrontierResource(item))
                {
                    count += Math.Max(1, item.Count);
                }
            }

            return count;
        }

        public static FrontierResourceCounts GetCarriedResourceCounts(GamePlayer player)
        {
            FrontierResourceCounts counts = new();
            if (player?.Inventory == null)
                return counts;

            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (!IsFrontierResource(item))
                {
                    continue;
                }

                int count = Math.Max(1, item.Count);
                switch (GetFrontierResourceRealm(item))
                {
                    case eRealm.Albion:
                        counts.albion += count;
                        break;
                    case eRealm.Midgard:
                        counts.midgard += count;
                        break;
                    case eRealm.Hibernia:
                        counts.hibernia += count;
                        break;
                }
            }

            return counts;
        }

        public static bool WouldExceedFrontierResourceCarryCap(
            IEnumerable<DbInventoryItem> carriedItems,
            IEnumerable<DbInventoryItem> outgoingItems,
            IEnumerable<DbInventoryItem> incomingItems,
            out eRealm resourceRealm,
            out int finalCount)
        {
            Dictionary<eRealm, int> counts = new()
            {
                [eRealm.Albion] = 0,
                [eRealm.Midgard] = 0,
                [eRealm.Hibernia] = 0,
            };

            AddFrontierResourceCounts(counts, carriedItems, 1);
            AddFrontierResourceCounts(counts, outgoingItems, -1);
            AddFrontierResourceCounts(counts, incomingItems, 1);

            foreach (KeyValuePair<eRealm, int> count in counts)
            {
                if (count.Value > FrontierResourceCarryCap)
                {
                    resourceRealm = count.Key;
                    finalCount = count.Value;
                    return true;
                }
            }

            resourceRealm = eRealm.None;
            finalCount = 0;
            return false;
        }

        private static void AddFrontierResourceCounts(Dictionary<eRealm, int> counts, IEnumerable<DbInventoryItem> items, int multiplier)
        {
            if (items == null)
                return;

            foreach (DbInventoryItem item in items)
            {
                if (!IsFrontierResource(item))
                    continue;

                eRealm realm = GetFrontierResourceRealm(item);
                if (!counts.ContainsKey(realm))
                    continue;

                counts[realm] += Math.Max(1, item.Count) * multiplier;
            }
        }

        public static IEnumerable<DbInventoryItem> GetEligiblePveDropItems(GamePlayer player)
        {
            if (player?.Inventory == null)
                return Array.Empty<DbInventoryItem>();

            List<DbInventoryItem> items = new();
            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (item != null &&
                    item.Template != null &&
                    item.Template.DropsInGame &&
                    !IsFrontierResource(item) &&
                    !IsEligibleItem(item, out _) &&
                    item.Object_Type != (int)eObjectType.GenericItem)
                {
                    items.Add(item);
                }
            }

            items.Sort((left, right) =>
            {
                int nameComparison = Comparer<string>.Default.Compare(left.Name, right.Name);
                return nameComparison != 0 ? nameComparison : left.SlotPosition.CompareTo(right.SlotPosition);
            });

            return items;
        }

        public static bool TryGiveFrontierResource(GamePlayer player, int amount, out int given)
        {
            eRealm resourceRealm = player?.Realm ?? eRealm.None;
            return TryGiveFrontierResource(player, resourceRealm, amount, out given);
        }

        public static bool TryGiveFrontierResource(GamePlayer player, eRealm resourceRealm, int amount, out int given)
        {
            given = 0;
            if (player?.Inventory == null || amount <= 0)
                return false;

            FrontierResourceInfo info = GetFrontierResourceInfo(resourceRealm);
            int carried = GetCarriedFrontierResourcesForRealm(player, info.realm);
            int space = FrontierResourceCarryCap - carried;
            int toGive = Math.Min(space, amount);
            if (toGive <= 0)
            {
                player.Out.SendMessage($"You can only carry {FrontierResourceCarryCap} {info.name} at a time.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            DbItemTemplate template = EnsureFrontierResourceTemplate(info.realm);
            if (template == null)
                return false;

            GameInventoryItem item = GameInventoryItem.Create(template);
            item.Count = toGive;
            item.Creator = GatherResourceCreator;

            if (!player.Inventory.AddTemplate(item, toGive, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                player.Out.SendMessage("Your backpack is full.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            given = toGive;
            if (player is BTPlayer btPlayer)
                RefreshResourceTaskProgress(btPlayer);
            return true;
        }

        private static int GetCarriedFrontierResourcesForRealm(GamePlayer player, eRealm resourceRealm)
        {
            if (player?.Inventory == null)
                return 0;

            int count = 0;
            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (IsFrontierResource(item) && GetFrontierResourceRealm(item) == resourceRealm)
                {
                    count += Math.Max(1, item.Count);
                }
            }

            return count;
        }

        public static bool CanCarryFrontierResource(GamePlayer player, DbInventoryItem item, int count = 0)
        {
            if (!IsFrontierResource(item))
                return true;

            eRealm realm = GetFrontierResourceRealm(item);
            if (realm is not (eRealm.Albion or eRealm.Midgard or eRealm.Hibernia))
                return true;

            int carried = GetCarriedFrontierResourcesForRealm(player, realm);
            return carried + Math.Max(1, count > 0 ? count : item.Count) <= FrontierResourceCarryCap;
        }

        public static bool ValidateFrontierResourceTrade(
            GamePlayer receiver,
            IEnumerable<DbInventoryItem> incoming,
            IEnumerable<DbInventoryItem> outgoing,
            out string error)
        {
            error = null;
            if (receiver?.Inventory == null)
                return true;

            FrontierResourceCounts counts = GetCarriedResourceCounts(receiver);
            ApplyResourceDelta(counts, outgoing, -1);
            ApplyResourceDelta(counts, incoming, 1);

            foreach ((eRealm realm, int count) in new[]
            {
                (eRealm.Albion, counts.albion),
                (eRealm.Midgard, counts.midgard),
                (eRealm.Hibernia, counts.hibernia),
            })
            {
                if (count <= FrontierResourceCarryCap)
                    continue;

                FrontierResourceInfo info = GetFrontierResourceInfo(realm);
                error = $"{receiver.Name} can only carry {FrontierResourceCarryCap} {info.name} at a time.";
                return false;
            }

            return true;
        }

        private static void ApplyResourceDelta(FrontierResourceCounts counts, IEnumerable<DbInventoryItem> items, int multiplier)
        {
            if (counts == null || items == null)
                return;

            foreach (DbInventoryItem item in items)
            {
                if (!IsFrontierResource(item))
                {
                    continue;
                }

                int count = Math.Max(1, item.Count) * multiplier;
                switch (GetFrontierResourceRealm(item))
                {
                    case eRealm.Albion:
                        counts.albion += count;
                        break;
                    case eRealm.Midgard:
                        counts.midgard += count;
                        break;
                    case eRealm.Hibernia:
                        counts.hibernia += count;
                        break;
                }
            }
        }

        public static string BuildCrafterSignature(DbKeepReforgeOrder order)
        {
            if (order == null)
                return string.Empty;

            return string.IsNullOrWhiteSpace(order.CrafterName)
                ? $"Reforged at {order.KeepName}"
                : $"Reforged at {order.KeepName} by {order.CrafterName}";
        }

        public static byte GetUpgradedReforgeProcChance(byte procChance)
        {
            int baseProcChance = procChance > 0 ? procChance : 10;
            return (byte)Math.Min(byte.MaxValue, baseProcChance + 1);
        }

        public static int GetUpgradedReforgeMaxCharges(int maxCharges)
        {
            return maxCharges > 0 ? maxCharges + 5 : maxCharges;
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

        public static DbFrontierResourceStorage GetKeepResourceStorage(AbstractGameKeep keep)
        {
            return keep == null ? null : GetResourceStorage(StorageTypeKeep, keep.KeepID);
        }

        public static DbFrontierResourceStorage GetCampResourceStorage(GameSupplyCamp camp)
        {
            return camp == null ? null : GetResourceStorage(StorageTypeCamp, camp.CampID);
        }

        public static int TurnInCarriedResourcesToKeep(BTPlayer player, AbstractGameKeep keep)
        {
            player?.Out.SendMessage("Select a keep reforge order and use Add Resources to add resources directly to it.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return 0;
        }

        public static int TurnInCarriedResourcesToCamp(BTPlayer player, GameSupplyCamp camp)
        {
            if (player == null || camp == null || camp.Realm != player.Realm)
                return 0;

            int turnedIn = TakeCarriedResources(player, GetCampResourceStorage(camp), out int albion, out int midgard, out int hibernia);
            if (turnedIn > 0)
            {
                camp.GenerateSupplies(turnedIn);
                AwardResourceContribution(player, turnedIn);
                AwardResourceTaskCompletions(player, turnedIn, StorageTypeCamp, camp.CampID);
                AuditLogService.Record(player, AuditLogService.KeepReforgeResourcesTurnedIn, new
                {
                    player = AuditLogService.SnapshotPlayer(player),
                    deliveryTarget = "camp",
                    camp = new
                    {
                        id = camp.CampID,
                        name = camp.CampName,
                        realm = camp.Realm.ToString(),
                        regionId = camp.CurrentRegionID,
                        x = camp.X,
                        y = camp.Y,
                        z = camp.Z,
                    },
                    resources = SnapshotResourceCounts(albion, midgard, hibernia),
                    totalTurnedIn = turnedIn,
                });
                player.Out.SendMessage($"You turn in {turnedIn} frontier resources to {camp.CampName}: {FormatResourceCounts(albion, midgard, hibernia)}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            return turnedIn;
        }

        public static bool HasActiveReforgeAtKeep(AbstractGameKeep keep)
        {
            if (keep == null)
                return false;

            foreach (DbKeepReforgeOrder order in GameServer.Database.SelectObjects<DbKeepReforgeOrder>(DB.Column(nameof(DbKeepReforgeOrder.KeepId)).IsEqualTo((int)keep.KeepID)))
            {
                if (order?.Status is (int)KeepReforgeOrderStatus.AwaitingMaterials
                    or (int)KeepReforgeOrderStatus.ReadyForCrafter
                    or (int)KeepReforgeOrderStatus.Initiating
                    or (int)KeepReforgeOrderStatus.InProgress)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsActiveReforgeKeep(AbstractGameKeep keep)
        {
            if (keep?.CurrentZone == null)
                return false;

            return FrontierPortalService.IsPrimaryZone(keep.CurrentZone)
                || FrontierPortalService.IsSecondaryZone(keep.CurrentZone);
        }

        public static FrontierResourceTaskState StartResourceTask(BTPlayer player, string taskType, int locationId, string locationName)
        {
            if (player == null)
                return null;

            FrontierResourceTaskState state = new()
            {
                taskType = taskType,
                locationId = locationId,
                locationName = locationName,
                current = Math.Min(FrontierResourceCarryCap, CountCarriedFrontierResources(player)),
                target = FrontierResourceCarryCap,
                startedAt = DateTime.UtcNow,
            };

            SaveResourceTask(player, state);
            player.Out.SendMessage($"Task started: gather {state.target} frontier resources and return to {locationName}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            return state;
        }

        public static FrontierResourceTaskState EnsureResourceTask(BTPlayer player, string taskType, int locationId, string locationName)
        {
            FrontierResourceTaskState existing = GetResourceTask(player);
            if (existing != null
                && existing.completedAt == DateTime.MinValue
                && string.Equals(existing.taskType, taskType, StringComparison.OrdinalIgnoreCase)
                && existing.locationId == locationId)
                return existing;

            return StartResourceTask(player, taskType, locationId, locationName);
        }

        public static FrontierResourceTaskState GetResourceTask(BTPlayer player)
        {
            DbCharacterXTaskProgress progress = GetResourceTaskProgress(player, false);
            if (string.IsNullOrWhiteSpace(progress?.Progress))
                return null;

            try
            {
                return JsonConvert.DeserializeObject<FrontierResourceTaskState>(progress.Progress);
            }
            catch
            {
                return null;
            }
        }

        public static FrontierResourceTaskState RefreshResourceTaskProgress(BTPlayer player)
        {
            FrontierResourceTaskState task = GetResourceTask(player);
            if (task == null || task.completedAt != DateTime.MinValue)
                return task;

            int previous = task.current;
            task.current = Math.Min(task.target, CountCarriedFrontierResources(player));
            SaveResourceTask(player, task);
            if (previous < task.target && task.current >= task.target)
                player.Out.SendMessage($"Resource task ready: return to {task.locationName} to complete the delivery.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            else if (task.current > previous)
                player.Out.SendMessage($"Resource task progress: {task.current}/{task.target} resources gathered for {task.locationName}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            return task;
        }

        public static string GetCampResourceTaskText(GameSupplyCamp camp)
        {
            if (camp == null)
                return string.Empty;

            DbFrontierResourceStorage storage = GetCampResourceStorage(camp);
            return "Frontier Resource Task: gather 5 frontier resources from nodes, then return here. "
                + "A full delivery earns task rewards and adds raw resources plus supplies to this camp.\n"
                + $"Stored raw resources: {storage.AlbionResources} Highland Lumber, {storage.MidgardResources} Runic Ore, {storage.HiberniaResources} Verdant Fiber.";
        }

        public static string GetKeepResourceTaskText(AbstractGameKeep keep)
        {
            if (keep == null)
                return string.Empty;

            string activeText = HasActiveReforgeAtKeep(keep)
                ? "Select an active reforge order and deposit resources directly into it."
                : "No active reforge is currently asking for deliveries.";

            return "Keep Resource Delivery Task: gather 5 frontier resources and bring them to this keep. "
                + "Orders need 5/5/5 to start; after the craft starts, each additional resource cuts 15 minutes from the active order timer.\n"
                + activeText;
        }

        public static IEnumerable<DbInventoryItem> GetEligibleInventoryItems(GamePlayer player)
        {
            if (player?.Inventory == null)
                return Array.Empty<DbInventoryItem>();

            List<DbInventoryItem> items = new();
            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (item != null && IsEligibleItem(item, out _))
                {
                    items.Add(item);
                }
            }

            items.Sort((left, right) => left.SlotPosition.CompareTo(right.SlotPosition));
            return items;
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

            List<KeepReforgeStatLine> currentStats = GetCurrentStatLines(item);
            Dictionary<int, int> currentStatsByProperty = new();
            foreach (KeepReforgeStatLine line in currentStats)
            {
                if (line == null)
                {
                    continue;
                }

                currentStatsByProperty.TryGetValue(line.property, out int currentValue);
                currentStatsByProperty[line.property] = currentValue + Math.Max(0, line.value);
            }

            Dictionary<int, KeepReforgeStatLine> statsByProperty = new();
            if (requestedStats != null)
            {
                foreach (KeepReforgeStatLine line in requestedStats)
                {
                    if (line == null || line.property <= 0 || line.value <= 0)
                    {
                        continue;
                    }

                    if (!statsByProperty.TryGetValue(line.property, out KeepReforgeStatLine statLine))
                    {
                        statLine = new KeepReforgeStatLine
                        {
                            property = line.property,
                        };
                        statsByProperty[line.property] = statLine;
                    }

                    statLine.value += Math.Max(0, line.value);
                    statLine.locked |= line.locked;
                }
            }

            List<KeepReforgeStatLine> stats = new(statsByProperty.Values);
            stats.Sort((left, right) => left.property.CompareTo(right.property));

            if (stats.Count == 0)
                return Error("Choose at least one stat line");

            if (stats.Count > MaxLines)
                return Error($"Choose {MaxLines} stat lines or fewer");

            foreach (KeepReforgeStatLine line in stats)
            {
                if (!IsAllowedProperty((eProperty)line.property))
                    return Error($"{SkillBase.GetPropertyName((eProperty)line.property)} cannot be used for keep reforging");

                if (IsCappedToOriginalAllSkillProperty((eProperty)line.property))
                {
                    if (!currentStatsByProperty.TryGetValue(line.property, out int originalValue) || originalValue <= 0)
                        return Error($"{SkillBase.GetPropertyName((eProperty)line.property)} can only be used if it was on the original item");

                    if (line.value > originalValue)
                        return Error($"{SkillBase.GetPropertyName((eProperty)line.property)} cannot be raised above its original value of {originalValue}");
                }

                if (line.locked)
                {
                    if (!currentStatsByProperty.TryGetValue(line.property, out int currentValue)
                        || currentValue != line.value)
                    {
                        return Error($"{SkillBase.GetPropertyName((eProperty)line.property)} can only be locked at its original value");
                    }
                }

                int cap = GetLineCap((eProperty)line.property, item.Level);
                if (line.value > cap)
                    return Error($"{SkillBase.GetPropertyName((eProperty)line.property)} is capped at {cap} on this item");
            }

            int originalSlotCount = currentStats.Count;
            if (stats.Count > originalSlotCount)
                return Error($"This item can only be reforged with {originalSlotCount} stat line{(originalSlotCount == 1 ? string.Empty : "s")}, matching its original slots");

            double originalUtility = GetReforgeUtilityBudget(item);
            double finalUtility = 0;
            foreach (KeepReforgeStatLine line in stats)
            {
                finalUtility += GetUtility(line.property, line.value);
            }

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

            DbInventoryItem item = FindBackpackItem(player, itemObjectId);
            if (item == null)
            {
                error = "The selected item must be in your backpack";
                return null;
            }

            List<KeepReforgeStatLine> requestedStats = CopyStatsOrCurrent(stats, item);
            KeepReforgeValidationResult statValidation = ValidateStats(item, requestedStats);
            if (!statValidation.success)
            {
                error = statValidation.error;
                return null;
            }

            eCraftingSkill craftSkill = GetRequiredCraftSkill(item);
            SalvageReturn salvage = new SalvageCalculator().GetSalvage(player, item, true);
            DbItemTemplate material = string.IsNullOrWhiteSpace(salvage?.ID) ? null : StartDbCache.GetItemTemplate(salvage.ID);
            if (material == null)
            {
                error = "This item does not produce a valid salvage material for reforge initiation";
                return null;
            }

            string orderId = Guid.NewGuid().ToString("N");
            int originalSlot = item.SlotPosition;
            object placedItemSnapshot = AuditLogService.SnapshotItem(item);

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
                OriginalUtility = Math.Round(GetReforgeUtilityBudget(item), 2),
                FinalUtility = statValidation.finalUtility,
                RequiredCraftSkill = (int)craftSkill,
                RequiredMaterialId = material.Id_nb,
                RequiredMaterialName = material.Name,
                MaterialsRequired = Math.Max(1, salvage.Count),
                MaterialsDeposited = 0,
                AlbionResourcesRequired = RealmResourcesPerSet,
                MidgardResourcesRequired = RealmResourcesPerSet,
                HiberniaResourcesRequired = RealmResourcesPerSet,
                FeedBlocksRequired = 0,
                FeedBlocksCompleted = 0,
                FeedBlockSeconds = 0,
                NextFeedAt = DateTime.MinValue,
                Status = (int)KeepReforgeOrderStatus.AwaitingMaterials,
                RequestedStatsJson = JsonConvert.SerializeObject(statValidation.stats),
                OwnerGuildId = player.Guild?.GuildID,
                OwnerGuildName = player.Guild?.Name,
                OwnerAllianceName = player.Guild?.alliance?.DbAlliance?.AllianceName,
                CreatedAt = DateTime.UtcNow,
            };

            GameServer.Database.AddObject(order);
            AuditLogService.Record(player, AuditLogService.KeepReforgeItemPlaced, new
            {
                player = AuditLogService.SnapshotPlayer(player),
                order = SnapshotOrder(order),
                item = placedItemSnapshot,
                originalSlot,
                requestedStats = SnapshotStats(statValidation.stats),
                requiredMaterial = new
                {
                    id = order.RequiredMaterialId,
                    name = order.RequiredMaterialName,
                    count = order.MaterialsRequired,
                },
                requiredResources = SnapshotResourceCounts(order.AlbionResourcesRequired, order.MidgardResourcesRequired, order.HiberniaResourcesRequired),
            });
            SpawnFrontierResourcesForOrder(keep);
            player.Out.SendMessage($"{order.ItemName} is locked in {keep.Name}. You can keep adjusting the draft stats until a crafter starts the reforge. Add 5 Highland Lumber, 5 Runic Ore, and 5 Verdant Fiber, then a crafter can spend {order.MaterialsRequired} {order.RequiredMaterialName} to begin the reforge. Final stats are chosen after the work completes.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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

            List<KeepReforgeStatLine> currentStats = CopyFirstStats(GetCurrentStatLines(item), MaxLines);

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

            if (order.Status is not (int)KeepReforgeOrderStatus.AwaitingMaterials
                and not (int)KeepReforgeOrderStatus.ReadyForCrafter
                and not (int)KeepReforgeOrderStatus.InProgress)
            {
                error = "That order is not accepting resources";
                return false;
            }

            if (order.Status == (int)KeepReforgeOrderStatus.InProgress)
            {
                int turnedIn = TakeCarriedResourcesForTimer(player, out int albion, out int midgard, out int hibernia);
                if (turnedIn <= 0)
                {
                    error = "You are not carrying frontier resources";
                    return false;
                }

                AwardResourceContribution(player, turnedIn);
                AwardResourceTaskCompletions(player, turnedIn, StorageTypeKeep, order.KeepId);
                int reduced = ApplyInProgressResourceReduction(order, turnedIn);
                AbstractGameKeep keep = GetNearbyFriendlyKeep(player);
                AuditLogService.Record(player, AuditLogService.KeepReforgeResourcesDeposited, new
                {
                    player = AuditLogService.SnapshotPlayer(player),
                    order = SnapshotOrder(order),
                    deliveryTarget = "keepLord",
                    keep = SnapshotKeep(keep),
                    phase = "timer",
                    resources = SnapshotResourceCounts(albion, midgard, hibernia),
                    totalDeposited = turnedIn,
                    timerReductionMinutes = reduced * 15,
                });
                player.Out.SendMessage($"You deposit {turnedIn} frontier resources into {order.ItemName}: {FormatResourceCounts(albion, midgard, hibernia)}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage($"{order.ItemName} timer reduced by {reduced * 15} minutes.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return true;
            }

            int deposited = DepositCarriedResourcesIntoOrder(player, order, out int albionDeposited, out int midgardDeposited, out int hiberniaDeposited);
            if (deposited <= 0)
            {
                int albNeed = Math.Max(0, order.AlbionResourcesRequired - order.AlbionResourcesStored);
                int midNeed = Math.Max(0, order.MidgardResourcesRequired - order.MidgardResourcesStored);
                int hibNeed = Math.Max(0, order.HiberniaResourcesRequired - order.HiberniaResourcesStored);
                error = $"This order still needs {albNeed} Highland Lumber, {midNeed} Runic Ore, and {hibNeed} Verdant Fiber.";
                return false;
            }

            AwardResourceContribution(player, deposited);
            AwardResourceTaskCompletions(player, deposited, StorageTypeKeep, order.KeepId);
            AbstractGameKeep currentKeep = GetNearbyFriendlyKeep(player);
            AuditLogService.Record(player, AuditLogService.KeepReforgeResourcesDeposited, new
            {
                player = AuditLogService.SnapshotPlayer(player),
                order = SnapshotOrder(order),
                deliveryTarget = "keepLord",
                keep = SnapshotKeep(currentKeep),
                phase = "initial",
                resources = SnapshotResourceCounts(albionDeposited, midgardDeposited, hiberniaDeposited),
                totalDeposited = deposited,
                storedResources = SnapshotResourceCounts(order.AlbionResourcesStored, order.MidgardResourcesStored, order.HiberniaResourcesStored),
                requiredResources = SnapshotResourceCounts(order.AlbionResourcesRequired, order.MidgardResourcesRequired, order.HiberniaResourcesRequired),
            });
            player.Out.SendMessage($"You add {deposited} frontier resources to {order.ItemName}: {FormatResourceCounts(albionDeposited, midgardDeposited, hiberniaDeposited)}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            if (OrderHasInitialResources(order))
            {
                order.Status = (int)KeepReforgeOrderStatus.ReadyForCrafter;
                GameServer.Database.SaveObject(order);
                player.Out.SendMessage($"{order.ItemName} has all frontier resources. A {CraftingMgr.GetSkillFriendlyName((eCraftingSkill)order.RequiredCraftSkill)} crafter can now start it with {order.MaterialsRequired} {order.RequiredMaterialName}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                NotifyOwnerExcept(order, $"{order.ItemName} is ready for a crafter at {order.KeepName}. Required material: {order.MaterialsRequired} {order.RequiredMaterialName}.", player.ObjectId);
                return true;
            }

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

            if (order.Status is not (int)KeepReforgeOrderStatus.AwaitingMaterials
                and not (int)KeepReforgeOrderStatus.ReadyForCrafter
                and not (int)KeepReforgeOrderStatus.Complete)
            {
                error = "Stats can only be changed before the reforge starts or after it completes";
                return false;
            }

            DbInventoryItem item = GetStoredItem(order);
            KeepReforgeValidationResult validation = ValidateStats(item, stats);
            if (!validation.success)
            {
                error = validation.error;
                return false;
            }

            order.FinalUtility = validation.finalUtility;
            order.RequestedStatsJson = JsonConvert.SerializeObject(validation.stats);
            GameServer.Database.SaveObject(order);

            return true;
        }

        public static KeepReforgeValidationResult ValidateCompletedOrderStats(BTPlayer player, string orderId, IEnumerable<KeepReforgeStatLine> stats)
        {
            DbKeepReforgeOrder order = GetOrder(orderId);
            if (order == null || player == null || order.OwnerPlayerId != player.ObjectId)
                return Error("That is not your reforge order");

            if (order.Status is not (int)KeepReforgeOrderStatus.AwaitingMaterials
                and not (int)KeepReforgeOrderStatus.ReadyForCrafter
                and not (int)KeepReforgeOrderStatus.Complete)
                return Error("Stats can only be checked before the reforge starts or after it completes");

            return ValidateStats(GetStoredItem(order), stats);
        }

        public static bool StartCraft(BTPlayer player, string orderId, out string error)
        {
            return StartCraft(player, orderId, null, out error);
        }

        public static bool StartCraft(BTPlayer player, string orderId, string pveDropItemId, out string error)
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
                error = "That order still needs frontier resources";
                return false;
            }

            eCraftingSkill requiredSkill = (eCraftingSkill)order.RequiredCraftSkill;
            int requiredSkillValue = Math.Max(1, order.ItemLevel * 20);
            if (player.GetCraftingSkillValue(requiredSkill) < requiredSkillValue)
            {
                error = $"You need {requiredSkillValue} {CraftingMgr.GetSkillFriendlyName(requiredSkill)} to start this reforge";
                return false;
            }

            DbInventoryItem pveDrop = FindBackpackItem(player, pveDropItemId);
            if (!string.IsNullOrWhiteSpace(pveDropItemId) && pveDrop == null)
            {
                error = "The optional PvE drop must be in your backpack.";
                return false;
            }

            AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(order.KeepId);
            if (!EnsureCapacityForStart(player, keep, order, out error))
                return false;

            if (!HasCraftMaterials(player, order.RequiredMaterialId, order.MaterialsRequired))
            {
                error = $"You need {order.MaterialsRequired} {order.RequiredMaterialName} in your backpack to start the craft.";
                return false;
            }

            if (!ConsumeCraftMaterials(player, order.RequiredMaterialId, order.MaterialsRequired))
            {
                error = $"You need {order.MaterialsRequired} {order.RequiredMaterialName} in your backpack to start the craft.";
                return false;
            }

            if (pveDrop != null)
            {
                order.PveDropItemId = pveDrop.Id_nb;
                order.PveDropItemName = pveDrop.Name;
                order.PveTargetKey = BuildPveTargetKey(pveDrop);
                player.Inventory.RemoveItem(pveDrop);
                player.Out.SendMessage($"{pveDrop.Name} is bound into the reforge. The finished item will grow a PvE bonus against matching enemies.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }

            order.Status = (int)KeepReforgeOrderStatus.Initiating;
            order.CrafterPlayerId = player.ObjectId;
            order.CrafterName = player.Name;
            order.MaterialsDeposited = order.MaterialsRequired;
            GameServer.Database.SaveObject(order);

            player.Out.SendMessage($"You begin the 10 second initiation craft for {order.ItemName}. Stand still and keep the forge work steady.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendTimerWindow($"Initiating {order.ItemName}", InitiationSeconds);
            NotifyOwnerExcept(order, $"{player.Name} has started the initiation craft for your {order.ItemName} at {order.KeepName}.", player.ObjectId);

            ECSGameTimer timer = new(player, InitiationTimerCallback, InitiationSeconds * 1000);
            timer.Properties.SetProperty("orderId", order.OrderId);
            timer.Properties.SetProperty("startX", player.X);
            timer.Properties.SetProperty("startY", player.Y);
            timer.Properties.SetProperty("startZ", player.Z);
            player.TempProperties.SetProperty(InitiationTimerProperty, timer);

            if (!string.Equals(order.OwnerPlayerId, player.ObjectId, StringComparison.Ordinal))
            {
                player.GainBountyPoints(CrafterBountyReward, false, false, true);
                player.Out.SendMessage($"You earn {CrafterBountyReward} bounty points for starting {order.OwnerName}'s keep reforge.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            return true;
        }

        public static bool Claim(BTPlayer player, string orderId, IEnumerable<KeepReforgeStatLine> stats, out string error)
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

            if (!CanUseOrderAtCurrentKeep(player, order, out error))
                return false;

            DbInventoryItem item = GetStoredItem(order);
            if (item == null)
            {
                error = "The stored item could not be found";
                return false;
            }

            List<KeepReforgeStatLine> requestedStats = CopyStats(stats);
            if (requestedStats.Count == 0)
            {
                requestedStats = string.IsNullOrWhiteSpace(order.RequestedStatsJson)
                    ? CopyFirstStats(GetCurrentStatLines(item), MaxLines)
                    : JsonConvert.DeserializeObject<List<KeepReforgeStatLine>>(order.RequestedStatsJson) ?? new List<KeepReforgeStatLine>();
            }

            KeepReforgeValidationResult validation = ValidateStats(item, requestedStats);
            if (!validation.success)
            {
                error = validation.error;
                return false;
            }

            object originalItemSnapshot = AuditLogService.SnapshotItem(item);
            GameInventoryItem reforgedItem = CreateUniqueReforgeItem(item, order, validation.stats);

            if (!player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, reforgedItem))
            {
                error = "Your backpack is full";
                return false;
            }

            ApplyPveReforgeBonus(order, reforgedItem);
            GameServer.Database.DeleteObject(item);

            order.ItemObjectId = reforgedItem.ObjectId;
            order.RequestedStatsJson = JsonConvert.SerializeObject(validation.stats);
            order.FinalUtility = validation.finalUtility;
            order.Status = (int)KeepReforgeOrderStatus.Claimed;
            GameServer.Database.SaveObject(order);
            AuditLogService.Record(player, AuditLogService.KeepReforgeItemClaimed, new
            {
                player = AuditLogService.SnapshotPlayer(player),
                order = SnapshotOrder(order),
                originalItem = originalItemSnapshot,
                reforgedItem = AuditLogService.SnapshotItem(reforgedItem),
                stats = SnapshotStats(validation.stats),
                originalUtility = order.OriginalUtility,
                finalUtility = order.FinalUtility,
                crafterSignature = reforgedItem.Creator,
                pveTargetKey = order.PveTargetKey,
            });
            player.Out.SendMessage($"{reforgedItem.Name} has been reforged and returned to you.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            if (!string.IsNullOrWhiteSpace(order.PveTargetKey))
                player.Out.SendMessage($"{reforgedItem.Name} now carries a growing PvE reforge bonus against {order.PveTargetKey}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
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
                (int)KeepReforgeOrderStatus.Initiating,
                (int)KeepReforgeOrderStatus.InProgress,
                (int)KeepReforgeOrderStatus.Complete,
                (int)KeepReforgeOrderStatus.Captured,
            ];

            List<DbKeepReforgeOrder> orders = new();
            foreach (DbKeepReforgeOrder order in GameServer.Database.SelectObjects<DbKeepReforgeOrder>(DB.Column(nameof(DbKeepReforgeOrder.KeepId)).IsEqualTo((int)keep.KeepID)))
            {
                if (order != null && order.Realm == (int)keep.Realm && intelStatuses.Contains(order.Status))
                {
                    orders.Add(order);
                }
            }

            foreach (DbKeepReforgeOrder order in orders)
                RefreshOrderStatus(order);

            DateTime now = DateTime.UtcNow;
            DateTime soonCutoff = now.AddMinutes(30);
            KeepReforgeIntel intel = new()
            {
                activeOrderCount = orders.Count,
                enemyRelicEmpowered = RelicMgr.KeepHoldsEnemyRelic(keep),
                speedMultiplier = RelicMgr.GetKeepReforgeSpeedMultiplier(keep),
            };

            DateTime nextCompletion = DateTime.MinValue;
            foreach (DbKeepReforgeOrder order in orders)
            {
                switch (order.Status)
                {
                    case (int)KeepReforgeOrderStatus.AwaitingMaterials:
                        intel.awaitingMaterialCount++;
                        break;
                    case (int)KeepReforgeOrderStatus.ReadyForCrafter:
                        intel.awaitingCrafterCount++;
                        break;
                    case (int)KeepReforgeOrderStatus.Initiating:
                        intel.inProgressCount++;
                        break;
                    case (int)KeepReforgeOrderStatus.InProgress:
                        intel.inProgressCount++;
                        if (order.CompletesAt > now)
                        {
                            if (nextCompletion == DateTime.MinValue || order.CompletesAt < nextCompletion)
                            {
                                nextCompletion = order.CompletesAt;
                            }

                            if (order.CompletesAt <= soonCutoff)
                            {
                                intel.completionSoonCount++;
                            }
                        }

                        break;
                    case (int)KeepReforgeOrderStatus.Complete:
                        intel.completeCount++;
                        break;
                    case (int)KeepReforgeOrderStatus.Captured:
                        intel.capturedCount++;
                        break;
                }
            }

            intel.nextCompletionSeconds = nextCompletion == DateTime.MinValue ? 0 : Math.Max(0, (int)(nextCompletion - now).TotalSeconds);
            return intel;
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

            if (!CanRefundInitialResources(player, order, out error))
                return false;

            if (!RefundInitialResources(player, order))
            {
                error = "Could not return the deposited keep reforge resources";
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

            List<DbKeepReforgeOrder> orders = new();
            foreach (DbKeepReforgeOrder order in GameServer.Database.SelectObjects<DbKeepReforgeOrder>(DB.Column(nameof(DbKeepReforgeOrder.KeepId)).IsEqualTo((int)keep.KeepID)))
            {
                if (order?.Status is (int)KeepReforgeOrderStatus.Initiating
                    or (int)KeepReforgeOrderStatus.InProgress
                    or (int)KeepReforgeOrderStatus.Captured
                    or (int)KeepReforgeOrderStatus.Complete)
                {
                    orders.Add(order);
                }
            }

            SpawnCaptureSpoilsChest(keep, capturedByRealm, orders);

            foreach (DbKeepReforgeOrder order in orders)
            {
                if (order.Status == (int)KeepReforgeOrderStatus.Complete)
                {
                    order.CapturedAt = DateTime.UtcNow;
                    order.CapturedByRealm = (int)capturedByRealm;
                    GameServer.Database.SaveObject(order);
                    NotifyOwner(order, $"{order.ItemName} was already reforged when {keep.Name} fell. It remains locked there until your realm holds the keep and you claim it.");
                    continue;
                }

                if (capturedByRealm == (eRealm)order.Realm)
                {
                    order.Status = (int)KeepReforgeOrderStatus.InProgress;
                    order.CapturedByRealm = 0;
                    NotifyOwner(order, $"{keep.Name} has been recovered. Your {order.ItemName} reforge is running again.");
                }
                else if (order.Status == (int)KeepReforgeOrderStatus.Captured
                    && order.CapturedByRealm > 0
                    && order.CapturedByRealm != (int)capturedByRealm)
                {
                    order.Status = (int)KeepReforgeOrderStatus.Spoiled;
                    order.FailureReason = "The original item was lost when a third realm captured the keep before its realm recovered it.";
                    NotifyOwner(order, $"{order.ItemName} was lost when a third realm captured {keep.Name} before your realm recovered it.", eChatType.CT_Important);
                }
                else
                {
                    order.Status = (int)KeepReforgeOrderStatus.Captured;
                    order.CapturedAt = DateTime.UtcNow;
                    order.CapturedByRealm = (int)capturedByRealm;
                    NotifyOwner(order, $"{keep.Name} has fallen while {order.ItemName} was reforging. Recapture it before another realm takes it, or the original item will be lost.");
                }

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
                (int)KeepReforgeOrderStatus.Initiating,
                (int)KeepReforgeOrderStatus.InProgress,
                (int)KeepReforgeOrderStatus.Complete,
                (int)KeepReforgeOrderStatus.Captured,
            ];

            List<DbKeepReforgeOrder> orders = new();
            foreach (DbKeepReforgeOrder order in GameServer.Database.SelectObjects<DbKeepReforgeOrder>(DB.Column(nameof(DbKeepReforgeOrder.Status)).IsIn(activeStatuses)))
            {
                if (order != null &&
                    (order.OwnerPlayerId == player.ObjectId || (keepId > 0 && order.KeepId == keepId && order.Realm == (int)player.Realm)))
                {
                    orders.Add(order);
                }
            }

            orders.Sort((left, right) => right.CreatedAt.CompareTo(left.CreatedAt));
            if (orders.Count > 40)
            {
                orders.RemoveRange(40, orders.Count - 40);
            }

            foreach (DbKeepReforgeOrder order in orders)
                RefreshOrderStatus(order);

            return orders;
        }

        public static List<DbKeepReforgeOrder> GetDebugOrdersForOwner(BTPlayer player)
        {
            if (player == null)
                return new List<DbKeepReforgeOrder>();

            List<int> statuses =
            [
                (int)KeepReforgeOrderStatus.AwaitingMaterials,
                (int)KeepReforgeOrderStatus.ReadyForCrafter,
                (int)KeepReforgeOrderStatus.Initiating,
                (int)KeepReforgeOrderStatus.InProgress,
                (int)KeepReforgeOrderStatus.Complete,
                (int)KeepReforgeOrderStatus.Captured,
                (int)KeepReforgeOrderStatus.Spoiled,
            ];

            List<DbKeepReforgeOrder> orders = new();
            foreach (DbKeepReforgeOrder order in GameServer.Database.SelectObjects<DbKeepReforgeOrder>(DB.Column(nameof(DbKeepReforgeOrder.OwnerPlayerId)).IsEqualTo(player.ObjectId)))
            {
                if (order != null && statuses.Contains(order.Status))
                {
                    orders.Add(order);
                }
            }

            orders.Sort((left, right) => right.CreatedAt.CompareTo(left.CreatedAt));
            return orders;
        }

        public static bool DebugGiveFrontierResources(BTPlayer player, eRealm resourceRealm, int count, out string error)
        {
            error = null;
            if (player?.Inventory == null)
            {
                error = "Player inventory unavailable.";
                return false;
            }

            if (resourceRealm is not (eRealm.Albion or eRealm.Midgard or eRealm.Hibernia))
            {
                error = "Resource realm must be Albion, Midgard, or Hibernia.";
                return false;
            }

            count = Math.Clamp(count, 1, 200);
            DbItemTemplate template = EnsureFrontierResourceTemplate(resourceRealm);
            GameInventoryItem item = GameInventoryItem.Create(template);
            item.Count = count;
            item.Creator = GatherResourceCreator;

            if (!player.ReceiveItem(null, item))
            {
                error = "Could not add resource item to backpack.";
                return false;
            }

            return true;
        }

        public static bool DebugFillInitialResources(BTPlayer player, DbKeepReforgeOrder order, out string error)
        {
            error = null;
            if (!CanDebugUseOwnerOrder(player, order, out error))
                return false;

            if (order.Status is not (int)KeepReforgeOrderStatus.AwaitingMaterials
                and not (int)KeepReforgeOrderStatus.ReadyForCrafter)
            {
                error = "Only awaiting or ready orders can have initial resources filled.";
                return false;
            }

            order.AlbionResourcesStored = Math.Max(order.AlbionResourcesStored, Math.Max(RealmResourcesPerSet, order.AlbionResourcesRequired));
            order.MidgardResourcesStored = Math.Max(order.MidgardResourcesStored, Math.Max(RealmResourcesPerSet, order.MidgardResourcesRequired));
            order.HiberniaResourcesStored = Math.Max(order.HiberniaResourcesStored, Math.Max(RealmResourcesPerSet, order.HiberniaResourcesRequired));
            order.Status = (int)KeepReforgeOrderStatus.ReadyForCrafter;
            GameServer.Database.SaveObject(order);
            NotifyOwner(order, $"{order.ItemName} debug resources filled. The order is ready for a crafter.");
            return true;
        }

        public static bool DebugStartCooking(BTPlayer player, DbKeepReforgeOrder order, out string error)
        {
            error = null;
            if (!CanDebugUseOwnerOrder(player, order, out error))
                return false;

            if (order.Status is not (int)KeepReforgeOrderStatus.AwaitingMaterials
                and not (int)KeepReforgeOrderStatus.ReadyForCrafter
                and not (int)KeepReforgeOrderStatus.Initiating)
            {
                error = "Only awaiting, ready, or initiating orders can be forced into cooking.";
                return false;
            }

            order.Status = (int)KeepReforgeOrderStatus.InProgress;
            order.CrafterPlayerId = player.ObjectId;
            order.CrafterName = player.Name;
            order.StartedAt = DateTime.UtcNow;
            order.FeedBlocksRequired = 0;
            order.FeedBlocksCompleted = 0;
            order.FeedBlockSeconds = 0;
            order.NextFeedAt = DateTime.MinValue;
            AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(order.KeepId);
            int durationHours = GetReforgeDurationHours(keep, (eRealm)order.Realm);
            order.CompletesAt = DateTime.UtcNow.AddHours(durationHours);
            GameServer.Database.SaveObject(order);
            NotifyOwner(order, $"{order.ItemName} debug-started reforging at {order.KeepName}. It will complete in {durationHours} hours.");
            return true;
        }

        public static bool DebugAdvanceFeedBlocks(BTPlayer player, DbKeepReforgeOrder order, int resources, out string error)
        {
            error = null;
            if (!CanDebugUseOwnerOrder(player, order, out error))
                return false;

            if (order.Status != (int)KeepReforgeOrderStatus.InProgress)
            {
                error = "Only in-progress orders can be advanced.";
                return false;
            }

            resources = Math.Clamp(resources, 1, 200);
            ApplyReforgeTimeReduction(order, resources, notifyOwner: true);
            return true;
        }

        public static bool DebugComplete(BTPlayer player, DbKeepReforgeOrder order, out string error)
        {
            error = null;
            if (!CanDebugUseOwnerOrder(player, order, out error))
                return false;

            if (order.Status is (int)KeepReforgeOrderStatus.Claimed
                or (int)KeepReforgeOrderStatus.Cancelled
                or (int)KeepReforgeOrderStatus.Spoiled)
            {
                error = "That order cannot be completed from its current status.";
                return false;
            }

            order.Status = (int)KeepReforgeOrderStatus.Complete;
            order.FeedBlocksRequired = 0;
            order.FeedBlocksCompleted = 0;
            order.FeedBlockSeconds = 0;
            order.NextFeedAt = DateTime.MinValue;
            order.CompletesAt = DateTime.UtcNow;
            GameServer.Database.SaveObject(order);
            NotifyOwner(order, $"{order.ItemName} debug-completed at {order.KeepName}. It can now be claimed.");
            return true;
        }

        public static List<string> DebugFinishAllCookingOrders()
        {
            return DebugFinishCookingOrders(null);
        }

        public static List<string> DebugFinishCookingOrdersForOwner(BTPlayer player)
        {
            if (player == null)
                return new List<string>();

            return DebugFinishCookingOrders(player.ObjectId);
        }

        private static List<string> DebugFinishCookingOrders(string ownerPlayerId)
        {
            List<int> cookingStatuses =
            [
                (int)KeepReforgeOrderStatus.Initiating,
                (int)KeepReforgeOrderStatus.InProgress,
            ];

            List<DbKeepReforgeOrder> orders = new();
            foreach (DbKeepReforgeOrder order in GameServer.Database.SelectObjects<DbKeepReforgeOrder>(DB.Column(nameof(DbKeepReforgeOrder.Status)).IsIn(cookingStatuses)))
            {
                if (order != null && (string.IsNullOrWhiteSpace(ownerPlayerId) || order.OwnerPlayerId == ownerPlayerId))
                {
                    orders.Add(order);
                }
            }

            orders.Sort((left, right) =>
            {
                int keepComparison = string.Compare(left.KeepName, right.KeepName, StringComparison.OrdinalIgnoreCase);
                if (keepComparison != 0)
                {
                    return keepComparison;
                }

                int ownerComparison = string.Compare(left.OwnerName, right.OwnerName, StringComparison.OrdinalIgnoreCase);
                return ownerComparison != 0 ? ownerComparison : string.Compare(left.ItemName, right.ItemName, StringComparison.OrdinalIgnoreCase);
            });

            DateTime now = DateTime.UtcNow;
            List<string> completed = new();
            foreach (DbKeepReforgeOrder order in orders)
            {
                order.Status = (int)KeepReforgeOrderStatus.Complete;
                order.FeedBlocksRequired = 0;
                order.FeedBlocksCompleted = 0;
                order.FeedBlockSeconds = 0;
                order.NextFeedAt = DateTime.MinValue;
                order.CompletesAt = now;
                GameServer.Database.SaveObject(order);

                string line = $"{order.ItemName} for {order.OwnerName} at {order.KeepName}";
                completed.Add(line);
                NotifyOwner(order, $"{order.ItemName} has finished reforging at {order.KeepName}. It can now be claimed.");
            }

            return completed;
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
                    stats.Add(new KeepReforgeStatLine
                    {
                        property = property,
                        value = value,
                        locked = IsAllSkillsProperty((eProperty)property),
                    });
            }
        }

        public static double GetUtility(int property, int value)
        {
            return GameInventoryItem.GetSingleUtility(property, value);
        }

        private static bool IsAllSkillsProperty(eProperty property)
        {
            return property is eProperty.AllSkills
                or eProperty.AllMagicSkills
                or eProperty.AllMeleeWeaponSkills
                or eProperty.AllDualWieldingSkills
                or eProperty.AllArcherySkills;
        }

        private static bool IsCappedToOriginalAllSkillProperty(eProperty property)
        {
            return property is eProperty.AllSkills
                or eProperty.AllMagicSkills
                or eProperty.AllMeleeWeaponSkills
                or eProperty.AllArcherySkills;
        }

        private static KeepReforgeValidationResult Error(string error)
        {
            return new KeepReforgeValidationResult { success = false, error = error };
        }

        private static List<KeepReforgeStatLine> CopyStatsOrCurrent(IEnumerable<KeepReforgeStatLine> stats, DbInventoryItem item)
        {
            List<KeepReforgeStatLine> copiedStats = CopyStats(stats);
            return copiedStats.Count > 0 ? copiedStats : CopyFirstStats(GetCurrentStatLines(item), MaxLines);
        }

        private static List<KeepReforgeStatLine> CopyStats(IEnumerable<KeepReforgeStatLine> stats)
        {
            List<KeepReforgeStatLine> copiedStats = new();
            if (stats == null)
            {
                return copiedStats;
            }

            foreach (KeepReforgeStatLine stat in stats)
            {
                if (stat != null)
                {
                    copiedStats.Add(stat);
                }
            }

            return copiedStats;
        }

        private static List<KeepReforgeStatLine> CopyFirstStats(List<KeepReforgeStatLine> stats, int count)
        {
            List<KeepReforgeStatLine> copiedStats = new();
            if (stats == null || count <= 0)
            {
                return copiedStats;
            }

            int statCount = Math.Min(count, stats.Count);
            for (int i = 0; i < statCount; i++)
            {
                KeepReforgeStatLine stat = stats[i];
                if (stat != null)
                {
                    copiedStats.Add(stat);
                }
            }

            return copiedStats;
        }

        private static bool CanDebugUseOwnerOrder(BTPlayer player, DbKeepReforgeOrder order, out string error)
        {
            error = null;
            if (player == null)
            {
                error = "Player unavailable.";
                return false;
            }

            if (order == null)
            {
                error = "Reforge order not found.";
                return false;
            }

            if (!string.Equals(order.OwnerPlayerId, player.ObjectId, StringComparison.Ordinal))
            {
                error = "Debug keepforge commands can only progress your own reforge orders.";
                return false;
            }

            return true;
        }

        private static string FormatResourceCounts(int albion, int midgard, int hibernia)
        {
            return $"{albion} Highland Lumber, {midgard} Runic Ore, {hibernia} Verdant Fiber";
        }

        private static BTPlayer GetOnlineOwner(DbKeepReforgeOrder order)
        {
            if (order == null)
                return null;

            eRealm realm = (eRealm)order.Realm;
            foreach (GamePlayer player in ClientService.Instance.GetPlayersOfRealm(realm))
            {
                if (player is BTPlayer btPlayer &&
                    (string.Equals(btPlayer.ObjectId, order.OwnerPlayerId, StringComparison.Ordinal)
                        || string.Equals(btPlayer.Name, order.OwnerName, StringComparison.OrdinalIgnoreCase)))
                {
                    return btPlayer;
                }
            }

            return null;
        }

        private static void NotifyOwner(DbKeepReforgeOrder order, string message, eChatType chatType = eChatType.CT_Important)
        {
            NotifyOwnerExcept(order, message, null, chatType);
        }

        private static void NotifyOwnerExcept(DbKeepReforgeOrder order, string message, string exceptPlayerId, eChatType chatType = eChatType.CT_Important)
        {
            BTPlayer owner = GetOnlineOwner(order);
            if (owner == null || string.Equals(owner.ObjectId, exceptPlayerId, StringComparison.Ordinal))
                return;

            owner.Out.SendMessage(message, chatType, eChatLoc.CL_SystemWindow);
        }

        private static void NotifyKeepRealm(AbstractGameKeep keep, eRealm realm, string message, eChatType chatType = eChatType.CT_Important)
        {
            if (keep?.CurrentRegion == null || realm is not (eRealm.Albion or eRealm.Midgard or eRealm.Hibernia))
                return;

            foreach (GamePlayer player in ClientService.Instance.GetPlayersOfRegionAndRealm(keep.CurrentRegion, realm))
                player.Out.SendMessage(message, chatType, eChatLoc.CL_SystemWindow);
        }

        private static double GetItemUtility(DbInventoryItem item)
        {
            if (item == null)
                return 0;

            if (item.Utility > 0)
                return item.Utility;

            return new GameInventoryItem(item).GetTotalUtility();
        }

        private static double GetReforgeUtilityBudget(DbInventoryItem item)
        {
            if (item == null)
                return 0;

            double storedUtility = GetItemUtility(item);
            double currentStatUtility = 0;
            foreach (KeepReforgeStatLine line in GetCurrentStatLines(item))
            {
                currentStatUtility += GetUtility(line.property, line.value);
            }

            return Math.Max(storedUtility, currentStatUtility);
        }

        private static bool IsJewelry(DbInventoryItem item)
        {
            return item.Object_Type == (int)eObjectType.Magical
                || item.Item_Type is >= 23 and <= 26;
        }

        private static bool IsAllowedProperty(eProperty property)
        {
            if (IsUnsupportedKeepReforgeProperty(property))
                return false;

            return property is (>= eProperty.Stat_First and <= eProperty.Stat_Last)
                or eProperty.Acuity
                or eProperty.MaxMana
                or eProperty.MaxHealth
                || property is >= eProperty.Resist_First and <= eProperty.Resist_Last
                || property is >= eProperty.Skill_First and <= eProperty.Skill_Last
                || property is eProperty.AllSkills
                    or eProperty.AllMagicSkills
                    or eProperty.AllMeleeWeaponSkills
                    or eProperty.AllDualWieldingSkills
                    or eProperty.AllArcherySkills;
        }

        private static bool IsUnsupportedKeepReforgeProperty(eProperty property)
        {
            return property is eProperty.Skill_EtherealShriek
                or eProperty.Skill_PhantasmalWail
                or eProperty.Skill_SpectralForce
                or eProperty.Skill_SpectralGuard
                or eProperty.Skill_Cursing
                or eProperty.Skill_Hexing
                or eProperty.Skill_Witchcraft
                or eProperty.Focus_EtherealShriek
                or eProperty.Focus_PhantasmalWail
                or eProperty.Focus_SpectralForce
                or eProperty.Focus_Cursing
                or eProperty.Focus_Hexing
                or eProperty.Focus_Witchcraft;
        }

        private static int GetLineCap(eProperty property, int itemLevel)
        {
            int level = Math.Clamp(itemLevel, 1, 50);
            if (property is (>= eProperty.Stat_First and <= eProperty.Stat_Last) or eProperty.Acuity)
                return Math.Min(75, Math.Max(3, (int)Math.Round(level * 1.5)));
            if (property is >= eProperty.Resist_First and <= eProperty.Resist_Last)
                return Math.Min(26, Math.Max(1, (int)Math.Ceiling(level / 2.0)));
            if (property is >= eProperty.Skill_First and <= eProperty.Skill_Last
                || property is eProperty.AllMagicSkills or eProperty.AllMeleeWeaponSkills or eProperty.AllDualWieldingSkills or eProperty.AllArcherySkills)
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
            string id = null;
            foreach (var material in EnhancementManager.SALVAGE_MATERIALS)
            {
                if (material.Realm == realm && material.Type == materialType && material.Tier == tier)
                {
                    id = material.Id_nb;
                    break;
                }
            }

            return string.IsNullOrEmpty(id) ? null : StartDbCache.GetItemTemplate(id);
        }

        private static void SpawnFrontierResourcesForOrder(AbstractGameKeep keep)
        {
            ResourceGatheringSpawner.ReconcileKeepReforgeFrontierResources();
        }

        private static DbFrontierResourceStorage GetResourceStorage(string storageType, int storageKey)
        {
            string id = $"{storageType}:{storageKey}";
            DbFrontierResourceStorage storage = GameServer.Database.FindObjectByKey<DbFrontierResourceStorage>(id);
            if (storage != null)
                return storage;

            storage = new DbFrontierResourceStorage
            {
                StorageId = id,
                StorageType = storageType,
                StorageKey = storageKey,
                LastUpdated = DateTime.UtcNow,
            };
            GameServer.Database.AddObject(storage);
            return storage;
        }

        private static int TakeCarriedResources(BTPlayer player, DbFrontierResourceStorage storage, out int albion, out int midgard, out int hibernia)
        {
            albion = 0;
            midgard = 0;
            hibernia = 0;
            if (player?.Inventory == null || storage == null)
                return 0;

            List<DbInventoryItem> resources = new();
            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (IsFrontierResource(item))
                {
                    resources.Add(item);
                }
            }

            foreach (DbInventoryItem item in resources)
            {
                int count = Math.Max(1, item.Count);
                switch (GetFrontierResourceRealm(item))
                {
                    case eRealm.Albion:
                        albion += count;
                        storage.AlbionResources += count;
                        break;
                    case eRealm.Midgard:
                        midgard += count;
                        storage.MidgardResources += count;
                        break;
                    case eRealm.Hibernia:
                        hibernia += count;
                        storage.HiberniaResources += count;
                        break;
                }

                player.Inventory.RemoveItem(item);
            }

            int total = albion + midgard + hibernia;
            if (total > 0)
            {
                storage.LastUpdated = DateTime.UtcNow;
                GameServer.Database.SaveObject(storage);
            }

            return total;
        }

        private static int DepositCarriedResourcesIntoOrder(BTPlayer player, DbKeepReforgeOrder order, out int albion, out int midgard, out int hibernia)
        {
            albion = 0;
            midgard = 0;
            hibernia = 0;
            if (player?.Inventory == null || order == null)
                return 0;

            List<DbInventoryItem> resources = new();
            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (IsFrontierResource(item))
                {
                    resources.Add(item);
                }
            }

            foreach (DbInventoryItem item in resources)
            {
                int count = Math.Max(1, item.Count);
                int take = 0;
                switch (GetFrontierResourceRealm(item))
                {
                    case eRealm.Albion:
                        take = Math.Min(count, Math.Max(0, order.AlbionResourcesRequired - order.AlbionResourcesStored));
                        order.AlbionResourcesStored += take;
                        albion += take;
                        break;
                    case eRealm.Midgard:
                        take = Math.Min(count, Math.Max(0, order.MidgardResourcesRequired - order.MidgardResourcesStored));
                        order.MidgardResourcesStored += take;
                        midgard += take;
                        break;
                    case eRealm.Hibernia:
                        take = Math.Min(count, Math.Max(0, order.HiberniaResourcesRequired - order.HiberniaResourcesStored));
                        order.HiberniaResourcesStored += take;
                        hibernia += take;
                        break;
                }

                if (take <= 0)
                    continue;

                if (take >= count)
                    player.Inventory.RemoveItem(item);
                else
                    player.Inventory.RemoveCountFromStack(item, take);
            }

            int total = albion + midgard + hibernia;
            if (total > 0)
                GameServer.Database.SaveObject(order);

            return total;
        }

        private static bool CanRefundInitialResources(BTPlayer player, DbKeepReforgeOrder order, out string error)
        {
            error = null;
            if (player?.Inventory == null || order == null)
            {
                error = "Player inventory unavailable";
                return false;
            }

            (eRealm realm, int count)[] refunds =
            [
                (eRealm.Albion, Math.Max(0, order.AlbionResourcesStored)),
                (eRealm.Midgard, Math.Max(0, order.MidgardResourcesStored)),
                (eRealm.Hibernia, Math.Max(0, order.HiberniaResourcesStored)),
            ];

            int emptySlots = player.Inventory.CountSlots(false, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            int newStacksNeeded = 1; // Stored item returned by cancellation.

            foreach ((eRealm realm, int count) in refunds)
            {
                if (count <= 0)
                    continue;

                FrontierResourceInfo info = GetFrontierResourceInfo(realm);
                DbItemTemplate template = EnsureFrontierResourceTemplate(realm);
                if (template == null)
                {
                    error = $"Could not find {info.name} for refund";
                    return false;
                }

                int carried = GetCarriedFrontierResourcesForRealm(player, realm);
                if (carried + count > FrontierResourceCarryCap)
                {
                    error = $"Make room for {count} {info.name} before cancelling this reforge.";
                    return false;
                }

                int remaining = count;
                foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                {
                    if (item == null || !string.Equals(item.Id_nb, info.templateId, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    remaining -= Math.Max(0, Math.Max(1, item.MaxCount) - Math.Max(1, item.Count));
                    if (remaining <= 0)
                        break;
                }

                if (remaining > 0)
                    newStacksNeeded += (int)Math.Ceiling(remaining / (double)Math.Max(1, template.MaxCount));
            }

            if (newStacksNeeded > emptySlots)
            {
                error = "Make room in your backpack for the cancelled item and deposited keep reforge resources.";
                return false;
            }

            return true;
        }

        private static bool RefundInitialResources(BTPlayer player, DbKeepReforgeOrder order)
        {
            if (player?.Inventory == null || order == null)
                return false;

            if (!RefundFrontierResource(player, eRealm.Albion, order.AlbionResourcesStored)
                || !RefundFrontierResource(player, eRealm.Midgard, order.MidgardResourcesStored)
                || !RefundFrontierResource(player, eRealm.Hibernia, order.HiberniaResourcesStored))
            {
                return false;
            }

            order.AlbionResourcesStored = 0;
            order.MidgardResourcesStored = 0;
            order.HiberniaResourcesStored = 0;
            return true;
        }

        private static bool RefundFrontierResource(BTPlayer player, eRealm realm, int count)
        {
            count = Math.Max(0, count);
            if (count <= 0)
                return true;

            DbItemTemplate template = EnsureFrontierResourceTemplate(realm);
            if (template == null)
                return false;

            GameInventoryItem item = GameInventoryItem.Create(template);
            item.Count = count;
            item.Creator = GatherResourceCreator;
            return player.Inventory.AddTemplate(item, count, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
        }

        private static int TakeCarriedResourcesForTimer(BTPlayer player, out int albion, out int midgard, out int hibernia)
        {
            albion = 0;
            midgard = 0;
            hibernia = 0;
            if (player?.Inventory == null)
                return 0;

            List<DbInventoryItem> resources = new();
            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (IsFrontierResource(item))
                {
                    resources.Add(item);
                }
            }

            foreach (DbInventoryItem item in resources)
            {
                int count = Math.Max(1, item.Count);
                switch (GetFrontierResourceRealm(item))
                {
                    case eRealm.Albion:
                        albion += count;
                        break;
                    case eRealm.Midgard:
                        midgard += count;
                        break;
                    case eRealm.Hibernia:
                        hibernia += count;
                        break;
                }

                player.Inventory.RemoveItem(item);
            }

            return albion + midgard + hibernia;
        }

        private static bool OrderHasInitialResources(DbKeepReforgeOrder order)
        {
            return order != null
                && order.AlbionResourcesStored >= order.AlbionResourcesRequired
                && order.MidgardResourcesStored >= order.MidgardResourcesRequired
                && order.HiberniaResourcesStored >= order.HiberniaResourcesRequired;
        }

        private static void AwardResourceContribution(BTPlayer player, int resourceCount)
        {
            if (player?.FrontierParticipant == null || resourceCount <= 0)
                return;

            var effortResult = player.FrontierParticipant.AddEffortAndGetTotal(resourceCount * ResourceContributionPoints);
            if (effortResult.gained > 0)
                player.Out.SendMessage($"You gain {effortResult.gained} contribution points for frontier resources.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static void AwardResourceTaskCompletions(BTPlayer player, int resourceCount, string taskType, int locationId)
        {
            if (player == null || resourceCount < FrontierResourceCarryCap)
                return;

            int completions = resourceCount / FrontierResourceCarryCap;
            FrontierResourceTaskState task = GetResourceTask(player);
            bool targetedCompletion = task != null
                && string.Equals(task.taskType, taskType, StringComparison.OrdinalIgnoreCase)
                && task.locationId == locationId;

            for (int i = 0; i < completions; i++)
            {
                player.FrontierParticipant?.AddEffort(50);
                long xp = (long)Math.Max(0, Math.Round((player.ExperienceForNextLevel - player.ExperienceForCurrentLevel) * 0.10 * (1 - player.Level / 100.0)));
                if (xp > 0)
                    player.GainExperience(eXPSource.Task, xp, false);

                player.GainBountyPoints(500, false, false, true);
                player.AddMoney(EMoneySource.QuestReward, Money.GetMoney(0, 0, Math.Max(0, player.Level / 4), 0, 0));
            }

            if (targetedCompletion)
            {
                task.current = task.target;
                task.completedAt = DateTime.UtcNow;
                SaveResourceTask(player, task);
            }

            player.Out.SendMessage($"You complete {completions} frontier resource task{(completions == 1 ? string.Empty : "s")} and earn task rewards.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        private static DbCharacterXTaskProgress GetResourceTaskProgress(BTPlayer player, bool create)
        {
            if (player == null)
                return null;

            DbCharacterXTaskProgress progress = null;
            foreach (DbCharacterXTaskProgress item in GameServer.Database.SelectObjects<DbCharacterXTaskProgress>(DB.Column(nameof(DbCharacterXTaskProgress.Character_ID)).IsEqualTo(player.InternalID)))
            {
                if (string.Equals(item.Task, ResourceTaskProgressKey, StringComparison.Ordinal))
                {
                    progress = item;
                    break;
                }
            }

            if (progress != null || !create)
                return progress;

            progress = new DbCharacterXTaskProgress
            {
                Character_ID = player.InternalID,
                Task = ResourceTaskProgressKey,
            };
            GameServer.Database.AddObject(progress);
            return progress;
        }

        private static void SaveResourceTask(BTPlayer player, FrontierResourceTaskState state)
        {
            DbCharacterXTaskProgress progress = GetResourceTaskProgress(player, true);
            if (progress == null)
                return;

            progress.Progress = JsonConvert.SerializeObject(state);
            GameServer.Database.SaveObject(progress);
        }

        private static bool TryFeedInitialResourceSet(DbKeepReforgeOrder order, DbFrontierResourceStorage storage)
        {
            if (order == null || storage == null)
                return false;

            int albTake = Math.Min(storage.AlbionResources, Math.Max(0, order.AlbionResourcesRequired - order.AlbionResourcesStored));
            int midTake = Math.Min(storage.MidgardResources, Math.Max(0, order.MidgardResourcesRequired - order.MidgardResourcesStored));
            int hibTake = Math.Min(storage.HiberniaResources, Math.Max(0, order.HiberniaResourcesRequired - order.HiberniaResourcesStored));

            if (albTake + midTake + hibTake > 0)
            {
                storage.AlbionResources -= albTake;
                storage.MidgardResources -= midTake;
                storage.HiberniaResources -= hibTake;
                storage.LastUpdated = DateTime.UtcNow;
                order.AlbionResourcesStored += albTake;
                order.MidgardResourcesStored += midTake;
                order.HiberniaResourcesStored += hibTake;
                GameServer.Database.SaveObject(storage);
                GameServer.Database.SaveObject(order);
            }

            return order.AlbionResourcesStored >= order.AlbionResourcesRequired
                && order.MidgardResourcesStored >= order.MidgardResourcesRequired
                && order.HiberniaResourcesStored >= order.HiberniaResourcesRequired;
        }

        private static bool HasCraftMaterials(GamePlayer player, string materialId, int count)
        {
            if (player?.Inventory == null || string.IsNullOrWhiteSpace(materialId) || count <= 0)
                return false;

            int available = 0;
            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (item == null || !string.Equals(item.Id_nb, materialId, StringComparison.Ordinal))
                {
                    continue;
                }

                available += Math.Max(1, item.Count);
                if (available >= count)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ConsumeCraftMaterials(GamePlayer player, string materialId, int count)
        {
            return ConsumeItems(player, materialId, count);
        }

        private static bool ConsumeItems(GamePlayer player, string itemId, int count)
        {
            if (count <= 0)
                return true;

            if (player?.Inventory == null || string.IsNullOrWhiteSpace(itemId))
                return false;

            List<DbInventoryItem> matching = new();
            int available = 0;
            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (item == null || !string.Equals(item.Id_nb, itemId, StringComparison.Ordinal))
                {
                    continue;
                }

                matching.Add(item);
                available += Math.Max(1, item.Count);
            }

            if (available < count)
                return false;

            int remaining = count;
            foreach (DbInventoryItem item in matching)
            {
                if (remaining <= 0)
                    break;

                int itemCount = Math.Max(1, item.Count);
                int take = Math.Min(itemCount, remaining);
                if (take >= itemCount)
                    player.Inventory.RemoveItem(item);
                else
                    player.Inventory.RemoveCountFromStack(item, take);

                remaining -= take;
            }

            return true;
        }

        public static bool BuyPriorityContract(BTPlayer player, string orderId, out string error)
        {
            error = null;
            if (!IsEnabled)
            {
                error = "Keep reforging is not enabled.";
                return false;
            }

            DbKeepReforgeOrder order = GetOrder(orderId);
            if (order == null || order.OwnerPlayerId != player?.ObjectId)
            {
                error = "That is not your reforge order.";
                return false;
            }

            if (order.Status is not (int)KeepReforgeOrderStatus.AwaitingMaterials
                and not (int)KeepReforgeOrderStatus.ReadyForCrafter
                and not (int)KeepReforgeOrderStatus.Initiating
                and not (int)KeepReforgeOrderStatus.InProgress)
            {
                error = "Only active or pending reforges can receive a priority contract.";
                return false;
            }

            if (player.BountyPoints < PriorityContractCostBp)
            {
                error = $"You need {PriorityContractCostBp} bounty points for a priority contract.";
                return false;
            }

            player.RemoveBountyPoints(PriorityContractCostBp);
            order.PriorityContractUntil = DateTime.UtcNow.AddHours(PriorityContractHours);
            GameServer.Database.SaveObject(order);
            player.Out.SendMessage($"{order.ItemName} now has reforge priority for {PriorityContractHours} hours. It will be fed before lower-priority orders at {order.KeepName}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            return true;
        }

        private static DbInventoryItem FindBackpackItem(GamePlayer player, string itemObjectId)
        {
            if (player?.Inventory == null || string.IsNullOrWhiteSpace(itemObjectId))
                return null;

            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (item?.ObjectId == itemObjectId)
                {
                    return item;
                }
            }

            return null;
        }

        private static string BuildPveTargetKey(DbInventoryItem pveDrop)
        {
            List<string> tokens = BuildPveTargetTokens(pveDrop);
            return tokens.Count > 0 ? tokens[0] : pveDrop?.Name?.Trim() ?? string.Empty;
        }

        private static List<string> BuildPveTargetTokens(DbInventoryItem pveDrop)
        {
            List<string> rawValues =
            [
                pveDrop?.PackageID,
                pveDrop?.Id_nb,
                pveDrop?.Name,
            ];

            return BuildPveTargetTokens(rawValues, skipItemsToken: true);
        }

        private static void ApplyPveReforgeBonus(DbKeepReforgeOrder order, DbInventoryItem item)
        {
            if (order == null || item == null || string.IsNullOrWhiteSpace(order.PveTargetKey))
                return;

            DbKeepReforgePveBonus existing = null;
            foreach (DbKeepReforgePveBonus bonus in GameServer.Database.SelectObjects<DbKeepReforgePveBonus>(DB.Column(nameof(DbKeepReforgePveBonus.ItemObjectId)).IsEqualTo(item.ObjectId)))
            {
                if (bonus != null && string.Equals(bonus.TargetKey, order.PveTargetKey, StringComparison.OrdinalIgnoreCase))
                {
                    existing = bonus;
                    break;
                }
            }

            if (existing == null)
            {
                existing = new DbKeepReforgePveBonus
                {
                    BonusId = Guid.NewGuid().ToString("N"),
                    ItemObjectId = item.ObjectId,
                    TargetKey = order.PveTargetKey,
                    TargetTokensJson = JsonConvert.SerializeObject(BuildPveTargetTokensFromOrder(order)),
                    SourceItemId = order.PveDropItemId,
                    SourceItemName = order.PveDropItemName,
                    CreatedAt = DateTime.UtcNow,
                };
                GameServer.Database.AddObject(existing);
            }

            string line = $"Keep Reforge PvE: grows against {order.PveTargetKey}.";
            if (string.IsNullOrWhiteSpace(item.Description))
                item.Description = line;
            else if (!item.Description.Contains(line, StringComparison.OrdinalIgnoreCase))
                item.Description = $"{item.Description}\n{line}";
        }

        public static void ApplyPveBonusToAttack(AttackData ad)
        {
            if (ad?.Attacker is not GamePlayer || ad.Target is not GameNPC npc || ad.Weapon == null || ad.Damage <= 0)
                return;

            List<DbKeepReforgePveBonus> bonuses = new();
            foreach (DbKeepReforgePveBonus bonus in GameServer.Database.SelectObjects<DbKeepReforgePveBonus>(DB.Column(nameof(DbKeepReforgePveBonus.ItemObjectId)).IsEqualTo(ad.Weapon.ObjectId)))
            {
                if (bonus != null)
                {
                    bonuses.Add(bonus);
                }
            }

            if (bonuses.Count == 0)
                return;

            foreach (DbKeepReforgePveBonus bonus in bonuses)
            {
                if (!PveBonusMatchesTarget(bonus, npc))
                    continue;

                int percent = GetPveBonusDamagePercent(bonus.Power);
                int extraDamage = Math.Max(1, ad.Damage * percent / 100);
                ad.Damage += extraDamage;
                bonus.Power++;
                bonus.LastUsedAt = DateTime.UtcNow;
                GameServer.Database.SaveObject(bonus);
                if (ad.Attacker is GamePlayer player && ShouldNotifyPveBonusPower(bonus.Power))
                    player.Out.SendMessage($"{ad.Weapon.Name}'s keep reforge PvE bonus against {bonus.TargetKey} has grown to {bonus.Power} power ({GetPveBonusDamagePercent(bonus.Power)}% damage).", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                break;
            }
        }

        private static bool ShouldNotifyPveBonusPower(int power)
        {
            return power is 1 or 25 or 50 or 100 || power > 0 && power % 100 == 0;
        }

        private static List<string> BuildPveTargetTokensFromOrder(DbKeepReforgeOrder order)
        {
            List<string> rawValues =
            [
                order?.PveTargetKey,
                order?.PveDropItemId,
                order?.PveDropItemName,
            ];

            return BuildPveTargetTokens(rawValues, skipItemsToken: false);
        }

        private static List<string> BuildPveTargetTokens(List<string> rawValues, bool skipItemsToken)
        {
            List<string> tokens = new();
            HashSet<string> seenTokens = new(StringComparer.OrdinalIgnoreCase);
            if (rawValues == null)
            {
                return tokens;
            }

            foreach (string rawValue in rawValues)
            {
                if (string.IsNullOrWhiteSpace(rawValue) ||
                    (skipItemsToken && string.Equals(rawValue, "Items", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                string[] parts = rawValue.Split([' ', '_', '-', ':', '/', '\\', '[', ']', '(', ')'], StringSplitOptions.RemoveEmptyEntries);
                foreach (string part in parts)
                {
                    string token = part.Trim();
                    if (token.Length < 4 || int.TryParse(token, out _) || !seenTokens.Add(token))
                    {
                        continue;
                    }

                    tokens.Add(token);
                    if (tokens.Count == 8)
                    {
                        return tokens;
                    }
                }
            }

            return tokens;
        }

        private static bool PveBonusMatchesTarget(DbKeepReforgePveBonus bonus, GameNPC npc)
        {
            if (bonus == null || npc == null)
                return false;

            List<string> tokens = null;
            if (!string.IsNullOrWhiteSpace(bonus.TargetTokensJson))
            {
                try
                {
                    tokens = JsonConvert.DeserializeObject<List<string>>(bonus.TargetTokensJson);
                }
                catch
                {
                    tokens = null;
                }
            }

            tokens ??= [bonus.TargetKey];
            foreach (string token in tokens)
            {
                if (!string.IsNullOrWhiteSpace(token) &&
                    (npc.Name?.Contains(token, StringComparison.OrdinalIgnoreCase) == true
                        || npc.GuildName?.Contains(token, StringComparison.OrdinalIgnoreCase) == true
                        || npc.PackageID?.Contains(token, StringComparison.OrdinalIgnoreCase) == true))
                {
                    return true;
                }
            }

            return false;
        }

        public static List<DbKeepReforgePveBonus> GetPveBonuses(string itemObjectId)
        {
            if (string.IsNullOrWhiteSpace(itemObjectId))
                return new List<DbKeepReforgePveBonus>();

            List<DbKeepReforgePveBonus> bonuses = new();
            foreach (DbKeepReforgePveBonus bonus in GameServer.Database.SelectObjects<DbKeepReforgePveBonus>(DB.Column(nameof(DbKeepReforgePveBonus.ItemObjectId)).IsEqualTo(itemObjectId)))
            {
                if (bonus != null)
                {
                    bonuses.Add(bonus);
                }
            }

            bonuses.Sort((left, right) => right.Power.CompareTo(left.Power));
            return bonuses;
        }

        public static int GetPveBonusDamagePercent(int power)
        {
            return Math.Clamp(1 + (power / 100), 1, 10);
        }

        private static bool EnsureCapacityForStart(BTPlayer player, AbstractGameKeep keep, DbKeepReforgeOrder startingOrder, out string error)
        {
            error = null;
            if (keep == null)
                return true;

            int capacity = Math.Clamp((int)keep.Level, 1, 10);
            List<DbKeepReforgeOrder> running = new();
            foreach (DbKeepReforgeOrder order in GameServer.Database.SelectObjects<DbKeepReforgeOrder>(DB.Column(nameof(DbKeepReforgeOrder.KeepId)).IsEqualTo((int)keep.KeepID)))
            {
                if (order?.Status is (int)KeepReforgeOrderStatus.Initiating or (int)KeepReforgeOrderStatus.InProgress)
                {
                    running.Add(order);
                }
            }

            if (running.Count < capacity)
                return true;

            bool guildBypass = keep.Guild != null
                && player?.Guild != null
                && string.Equals(keep.Guild.GuildID, player.Guild.GuildID, StringComparison.Ordinal);
            if (!guildBypass)
            {
                error = $"{keep.Name} is already running {capacity} reforges.";
                return false;
            }

            DbKeepReforgeOrder displaced = null;
            int displacedScore = int.MaxValue;
            DateTime displacedCreatedAt = DateTime.MaxValue;
            foreach (DbKeepReforgeOrder order in running)
            {
                int score = GetPriorityScore(order, keep);
                if (displaced == null || score < displacedScore || (score == displacedScore && order.CreatedAt < displacedCreatedAt))
                {
                    displaced = order;
                    displacedScore = score;
                    displacedCreatedAt = order.CreatedAt;
                }
            }

            if (displaced == null)
                return true;

            displaced.Status = (int)KeepReforgeOrderStatus.Spoiled;
            displaced.FailureReason = $"Displaced by {keep.Guild.Name}'s guild bypass at {keep.Name}.";
            GameServer.Database.SaveObject(displaced);
            NotifyOwner(displaced, $"{displaced.ItemName} was displaced from {keep.Name}'s reforge queue by the keep-owning guild. The order has failed.");
            return true;
        }

        private static int GetPriorityScore(DbKeepReforgeOrder order, AbstractGameKeep keep)
        {
            if (order == null)
                return 0;

            bool contract = order.PriorityContractUntil > DateTime.UtcNow;
            bool guild = keep?.Guild != null
                && !string.IsNullOrWhiteSpace(order.OwnerGuildId)
                && string.Equals(order.OwnerGuildId, keep.Guild.GuildID, StringComparison.Ordinal);
            bool alliance = !guild
                && keep?.Guild?.alliance != null
                && !string.IsNullOrWhiteSpace(order.OwnerAllianceName)
                && string.Equals(order.OwnerAllianceName, keep.Guild.alliance.DbAlliance?.AllianceName, StringComparison.Ordinal);

            if (guild)
                return contract ? 600 : 500;
            if (alliance)
                return contract ? 400 : 300;
            return contract ? 200 : 100;
        }

        private static void FeedKeepReforges(AbstractGameKeep keep)
        {
            // Keep reforge resources are handled by selected orders.
        }

        private static void PullCampResourcesIntoKeep(AbstractGameKeep keep)
        {
            if (keep == null)
                return;

            DbFrontierResourceStorage keepStorage = GetKeepResourceStorage(keep);
            foreach (GameSupplyCamp camp in SupplyCampService.Instance.GetCampsByRegion(keep.CurrentRegion.ID))
            {
                if (camp.Realm != keep.Realm)
                {
                    continue;
                }

                DbFrontierResourceStorage campStorage = GetCampResourceStorage(camp);
                if (campStorage == null)
                    continue;

                keepStorage.AlbionResources += campStorage.AlbionResources;
                keepStorage.MidgardResources += campStorage.MidgardResources;
                keepStorage.HiberniaResources += campStorage.HiberniaResources;
                campStorage.AlbionResources = 0;
                campStorage.MidgardResources = 0;
                campStorage.HiberniaResources = 0;
                campStorage.LastUpdated = DateTime.UtcNow;
                GameServer.Database.SaveObject(campStorage);
            }

            keepStorage.LastUpdated = DateTime.UtcNow;
            GameServer.Database.SaveObject(keepStorage);
        }

        private static bool TryConsumeStoredResources(DbFrontierResourceStorage storage, int count)
        {
            if (storage == null || count <= 0)
                return false;

            if (storage.AlbionResources + storage.MidgardResources + storage.HiberniaResources < count)
                return false;

            int remaining = count;
            int albionTake = Math.Min(storage.AlbionResources, remaining);
            storage.AlbionResources -= albionTake;
            remaining -= albionTake;

            int midgardTake = Math.Min(storage.MidgardResources, remaining);
            storage.MidgardResources -= midgardTake;
            remaining -= midgardTake;

            int hiberniaTake = Math.Min(storage.HiberniaResources, remaining);
            storage.HiberniaResources -= hiberniaTake;
            remaining -= hiberniaTake;

            storage.LastUpdated = DateTime.UtcNow;
            GameServer.Database.SaveObject(storage);
            return remaining == 0;
        }

        private static int ReduceInProgressReforgeByResources(DbKeepReforgeOrder order, DbFrontierResourceStorage storage, int resourceCount)
        {
            if (order == null || order.Status != (int)KeepReforgeOrderStatus.InProgress)
                return 0;

            int count = Math.Max(0, resourceCount);
            if (count == 0 || !TryConsumeStoredResources(storage, count))
                return 0;

            ApplyReforgeTimeReduction(order, count, notifyOwner: true);
            return count;
        }

        private static int ApplyInProgressResourceReduction(DbKeepReforgeOrder order, int resourceCount)
        {
            if (order == null || order.Status != (int)KeepReforgeOrderStatus.InProgress)
                return 0;

            int count = Math.Max(0, resourceCount);
            if (count == 0)
                return 0;

            ApplyReforgeTimeReduction(order, count, notifyOwner: true);
            return count;
        }

        private static void ApplyReforgeTimeReduction(DbKeepReforgeOrder order, int resourceCount, bool notifyOwner)
        {
            if (order == null || order.Status != (int)KeepReforgeOrderStatus.InProgress || resourceCount <= 0)
                return;

            DateTime now = DateTime.UtcNow;
            if (order.CompletesAt <= now)
            {
                order.Status = (int)KeepReforgeOrderStatus.Complete;
                order.CompletesAt = now;
                if (notifyOwner)
                    NotifyOwner(order, $"{order.ItemName} has finished reforging at {order.KeepName}. Return to the keep while your realm holds it to claim the item.");
                GameServer.Database.SaveObject(order);
                return;
            }

            int seconds = resourceCount * ResourceTimeReductionSeconds;
            order.CompletesAt = order.CompletesAt.AddSeconds(-seconds);
            if (order.CompletesAt <= now)
            {
                order.Status = (int)KeepReforgeOrderStatus.Complete;
                order.CompletesAt = now;
                if (notifyOwner)
                    NotifyOwner(order, $"{order.ItemName} has finished reforging at {order.KeepName}. Return to the keep while your realm holds it to claim the item.");
            }
            else if (notifyOwner)
            {
                NotifyOwner(order, $"{order.ItemName} timer reduced by {resourceCount * 15} minutes at {order.KeepName}.");
            }

            GameServer.Database.SaveObject(order);
        }

        private static void SpawnCaptureSpoilsChest(AbstractGameKeep keep, eRealm capturedByRealm, List<DbKeepReforgeOrder> orders)
        {
            if (keep == null || capturedByRealm is not (eRealm.Albion or eRealm.Midgard or eRealm.Hibernia))
                return;

            DbFrontierResourceStorage storage = GameServer.Database.FindObjectByKey<DbFrontierResourceStorage>($"{StorageTypeKeep}:{keep.KeepID}");
            if (storage != null && storage.AlbionResources + storage.MidgardResources + storage.HiberniaResources > 0)
            {
                storage.AlbionResources = 0;
                storage.MidgardResources = 0;
                storage.HiberniaResources = 0;
                storage.LastUpdated = DateTime.UtcNow;
                GameServer.Database.SaveObject(storage);
            }

            DbKeepReforgeOrder sourceOrder = null;
            if (orders != null)
            {
                foreach (DbKeepReforgeOrder order in orders)
                {
                    if (order?.Status is not ((int)KeepReforgeOrderStatus.Initiating
                        or (int)KeepReforgeOrderStatus.InProgress
                        or (int)KeepReforgeOrderStatus.Captured
                        or (int)KeepReforgeOrderStatus.Complete))
                    {
                        continue;
                    }

                    if (sourceOrder == null || order.OriginalUtility > sourceOrder.OriginalUtility)
                    {
                        sourceOrder = order;
                    }
                }
            }

            string rewardTemplateId = sourceOrder == null ? null : FindMatchingRewardTemplate(sourceOrder);
            if (string.IsNullOrWhiteSpace(rewardTemplateId))
                return;

            KeepReforgeSpoilsChest chest = new()
            {
                Name = $"{keep.Name} Reforge Spoils",
                Model = 1596,
                Realm = capturedByRealm,
                OwningRealm = capturedByRealm,
                AlbionResources = 0,
                MidgardResources = 0,
                HiberniaResources = 0,
                RewardTemplateId = rewardTemplateId,
                CurrentRegionID = keep.CurrentRegion.ID,
                X = keep.X + 120,
                Y = keep.Y + 120,
                Z = keep.Z,
                Heading = keep.Heading,
            };

            chest.AddToWorld();
            NotifyKeepRealm(keep, capturedByRealm, $"{keep.Name} has yielded a reforge spoils chest containing captured resources or a matched reforge prize.", eChatType.CT_Important);
        }

        private static string FindMatchingRewardTemplate(DbKeepReforgeOrder order)
        {
            if (order == null)
                return null;

            DbInventoryItem original = GetStoredItem(order);
            HashSet<int> originalSkillProps = GetSkillProperties(original);
            DbItemTemplate bestCandidate = null;
            int bestOverlap = int.MinValue;
            double bestUtilityDelta = double.MaxValue;
            int bestRandom = int.MaxValue;
            foreach (DbItemTemplate item in GameServer.Database.SelectAllObjects<DbItemTemplate>())
            {
                if (item == null ||
                    string.IsNullOrWhiteSpace(item.Id_nb) ||
                    item.Object_Type != order.ItemObjectType ||
                    item.Item_Type != order.ItemType ||
                    GameMoney.IsItemMoney(item.Name) ||
                    !HasAllowedClassOverlap(original?.AllowedClasses, item.AllowedClasses))
                {
                    continue;
                }

                double utilityDelta = Math.Abs(GetTemplateUtility(item) - order.OriginalUtility);
                if (utilityDelta > 5.0)
                {
                    continue;
                }

                int overlap = GetSkillPropertyOverlap(originalSkillProps, GetSkillProperties(item));
                int randomTieBreaker = Util.Random(100000);
                if (bestCandidate == null ||
                    overlap > bestOverlap ||
                    (overlap == bestOverlap && utilityDelta < bestUtilityDelta) ||
                    (overlap == bestOverlap && Math.Abs(utilityDelta - bestUtilityDelta) < 0.001 && randomTieBreaker < bestRandom))
                {
                    bestCandidate = item;
                    bestOverlap = overlap;
                    bestUtilityDelta = utilityDelta;
                    bestRandom = randomTieBreaker;
                }
            }

            return bestCandidate?.Id_nb;
        }

        private static bool HasAllowedClassOverlap(string originalAllowedClasses, string candidateAllowedClasses)
        {
            HashSet<string> original = SplitAllowedClasses(originalAllowedClasses);
            HashSet<string> candidate = SplitAllowedClasses(candidateAllowedClasses);

            if (original.Count == 0 || candidate.Count == 0)
                return true;

            return original.Overlaps(candidate);
        }

        private static HashSet<string> SplitAllowedClasses(string allowedClasses)
        {
            if (string.IsNullOrWhiteSpace(allowedClasses))
                return new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            HashSet<string> classes = new(StringComparer.OrdinalIgnoreCase);
            foreach (string value in Util.SplitCSV(allowedClasses, true))
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    classes.Add(value);
                }
            }

            return classes;
        }

        private static int GetSkillPropertyOverlap(HashSet<int> original, HashSet<int> candidate)
        {
            if (original == null || candidate == null || original.Count == 0 || candidate.Count == 0)
                return 0;

            int overlap = 0;
            foreach (int property in original)
            {
                if (candidate.Contains(property))
                {
                    overlap++;
                }
            }

            return overlap;
        }

        private static HashSet<int> GetSkillProperties(DbInventoryItem item)
        {
            HashSet<int> properties = new();
            if (item == null)
                return properties;

            Add(item.Bonus1Type);
            Add(item.Bonus2Type);
            Add(item.Bonus3Type);
            Add(item.Bonus4Type);
            Add(item.Bonus5Type);
            Add(item.Bonus6Type);
            Add(item.Bonus7Type);
            Add(item.Bonus8Type);
            Add(item.Bonus9Type);
            Add(item.Bonus10Type);
            return properties;

            void Add(int property)
            {
                if ((eProperty)property is >= eProperty.Skill_First and <= eProperty.Skill_Last
                    or eProperty.AllMagicSkills
                    or eProperty.AllMeleeWeaponSkills
                    or eProperty.AllDualWieldingSkills
                    or eProperty.AllArcherySkills
                    or eProperty.AllSkills)
                    properties.Add(property);
            }
        }

        private static HashSet<int> GetSkillProperties(DbItemTemplate item)
        {
            HashSet<int> properties = new();
            if (item == null)
                return properties;

            Add(item.Bonus1Type);
            Add(item.Bonus2Type);
            Add(item.Bonus3Type);
            Add(item.Bonus4Type);
            Add(item.Bonus5Type);
            Add(item.Bonus6Type);
            Add(item.Bonus7Type);
            Add(item.Bonus8Type);
            Add(item.Bonus9Type);
            Add(item.Bonus10Type);
            return properties;

            void Add(int property)
            {
                if ((eProperty)property is >= eProperty.Skill_First and <= eProperty.Skill_Last
                    or eProperty.AllMagicSkills
                    or eProperty.AllMeleeWeaponSkills
                    or eProperty.AllDualWieldingSkills
                    or eProperty.AllArcherySkills
                    or eProperty.AllSkills)
                    properties.Add(property);
            }
        }

        private static double GetTemplateUtility(DbItemTemplate item)
        {
            if (item == null)
                return 0;

            if (item.Utility > 0)
                return item.Utility;

            try
            {
                return ItemUtilityCalculator.GetTotalUtility(item);
            }
            catch
            {
                return 0;
            }
        }

        private static int InitiationTimerCallback(ECSGameTimer timer)
        {
            BTPlayer player = timer.Owner as BTPlayer;
            string orderId = timer.Properties.GetProperty<string>("orderId");
            DbKeepReforgeOrder order = GetOrder(orderId);

            player?.TempProperties.RemoveProperty(InitiationTimerProperty);
            player?.Out.SendCloseTimerWindow();

            if (player == null || order == null || order.Status != (int)KeepReforgeOrderStatus.Initiating)
                return 0;

            int startX = timer.Properties.GetProperty<int>("startX");
            int startY = timer.Properties.GetProperty<int>("startY");
            int startZ = timer.Properties.GetProperty<int>("startZ");
            if (player.InCombat || new Point3D(startX, startY, startZ).GetDistanceTo(player) > 120)
            {
                order.Status = (int)KeepReforgeOrderStatus.ReadyForCrafter;
                order.CrafterPlayerId = null;
                order.CrafterName = null;
                GameServer.Database.SaveObject(order);
                player.Out.SendMessage("The initiation craft was interrupted. The consumed crafting materials are lost.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                NotifyOwnerExcept(order, $"{player.Name}'s initiation craft for your {order.ItemName} was interrupted. The reforge is ready for another attempt at {order.KeepName}.", player.ObjectId);
                return 0;
            }

            AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(order.KeepId);
            order.Status = (int)KeepReforgeOrderStatus.InProgress;
            order.StartedAt = DateTime.UtcNow;
            order.FeedBlocksCompleted = 0;
            order.FeedBlocksRequired = 0;
            order.FeedBlockSeconds = 0;
            order.NextFeedAt = DateTime.MinValue;
            int durationHours = GetReforgeDurationHours(keep, (eRealm)order.Realm);
            order.CompletesAt = DateTime.UtcNow.AddHours(durationHours);
            GameServer.Database.SaveObject(order);

            eCraftingSkill requiredSkill = (eCraftingSkill)order.RequiredCraftSkill;
            player.GainCraftingSkill(requiredSkill, CrafterSkillReward);
            player.Out.SendMessage($"{order.ItemName} is now reforging in {order.KeepName}. It will complete in {durationHours} hours. Each additional frontier resource delivered to this order cuts 15 minutes from the timer.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            NotifyOwnerExcept(order, $"{order.ItemName} is now reforging in {order.KeepName}. Each additional frontier resource cuts 15 minutes from the timer.", player.ObjectId);
            NotifyKeepRealm(keep, (eRealm)order.Realm, $"{order.KeepName} has begun reforging {order.OwnerName}'s {order.ItemName}. Deliver frontier resources to shorten the timer.", eChatType.CT_System);
            return 0;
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

        private static object SnapshotOrder(DbKeepReforgeOrder order)
        {
            if (order == null)
                return null;

            return new
            {
                id = order.OrderId,
                keepId = order.KeepId,
                keepName = order.KeepName,
                realm = ((eRealm)order.Realm).ToString(),
                ownerPlayerId = order.OwnerPlayerId,
                ownerName = order.OwnerName,
                itemObjectId = order.ItemObjectId,
                itemName = order.ItemName,
                status = order.Status,
                statusName = Enum.IsDefined(typeof(KeepReforgeOrderStatus), order.Status)
                    ? GetOrderStatusDisplayName((KeepReforgeOrderStatus)order.Status)
                    : order.Status.ToString(),
            };
        }

        private static object SnapshotKeep(AbstractGameKeep keep)
        {
            if (keep == null)
                return null;

            return new
            {
                id = keep.KeepID,
                name = keep.Name,
                realm = keep.Realm.ToString(),
                regionId = keep.CurrentRegion?.ID ?? 0,
                x = keep.X,
                y = keep.Y,
                z = keep.Z,
            };
        }

        private static object SnapshotResourceCounts(int albion, int midgard, int hibernia)
        {
            return new
            {
                albion,
                midgard,
                hibernia,
                total = albion + midgard + hibernia,
            };
        }

        private static List<object> SnapshotStats(IEnumerable<KeepReforgeStatLine> stats)
        {
            List<object> snapshots = new();
            if (stats == null)
            {
                return snapshots;
            }

            foreach (KeepReforgeStatLine line in stats)
            {
                if (line == null)
                {
                    continue;
                }

                snapshots.Add(new
                {
                    property = line.property,
                    propertyName = SkillBase.GetPropertyName((eProperty)line.property),
                    value = line.value,
                    locked = line.locked,
                });
            }

            return snapshots;
        }

        private static GameInventoryItem CreateUniqueReforgeItem(DbInventoryItem sourceItem, DbKeepReforgeOrder order, List<KeepReforgeStatLine> stats)
        {
            DbItemUnique unique = new(sourceItem.Template);
            unique.Name = GetReforgedItemName(sourceItem.Name);
            GameInventoryItem reforgedItem = GameInventoryItem.Create(unique);
            reforgedItem.Count = Math.Max(1, sourceItem.Count);
            reforgedItem.Color = sourceItem.Color;
            reforgedItem.Emblem = sourceItem.Emblem;
            reforgedItem.Extension = sourceItem.Extension;
            reforgedItem.SalvageExtension = sourceItem.SalvageExtension;
            reforgedItem.Condition = sourceItem.Condition;
            reforgedItem.Durability = sourceItem.Durability;
            CopyReforgeEffectState(sourceItem, reforgedItem);
            reforgedItem.Experience = sourceItem.Experience;
            reforgedItem.IsTradable = false;
            PrependReforgeDescription(reforgedItem, order);
            reforgedItem.CopyBreadcrumbsFrom(sourceItem.GetBreadcrumbs());
            reforgedItem.AddBreadcrumb("Keep Reforged");

            ApplyStats(reforgedItem, stats);
            ApplyReforgeProcUpgrade(reforgedItem);
            reforgedItem.Creator = BuildCrafterSignature(order);
            return reforgedItem;
        }

        private static string GetReforgedItemName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "Reforged Item";

            string trimmedName = name.Trim();
            return trimmedName.StartsWith("Reforged ", StringComparison.OrdinalIgnoreCase)
                ? trimmedName
                : $"Reforged {trimmedName}";
        }

        private static void PrependReforgeDescription(DbInventoryItem item, DbKeepReforgeOrder order)
        {
            if (item == null || order == null || string.IsNullOrWhiteSpace(order.KeepName))
                return;

            string line = $"Reforged in {order.KeepName}.";
            if (string.IsNullOrWhiteSpace(item.Description))
            {
                item.Description = line;
                return;
            }

            if (item.Description.Contains(line, StringComparison.OrdinalIgnoreCase))
                return;

            item.Description = $"{line}\n{item.Description}";
        }

        private static void CopyReforgeEffectState(DbInventoryItem sourceItem, DbInventoryItem reforgedItem)
        {
            reforgedItem.Charges = sourceItem.Charges;
            reforgedItem.MaxCharges = sourceItem.MaxCharges;
            reforgedItem.SpellID = sourceItem.SpellID;
            reforgedItem.Charges1 = sourceItem.Charges1;
            reforgedItem.MaxCharges1 = sourceItem.MaxCharges1;
            reforgedItem.SpellID1 = sourceItem.SpellID1;
            reforgedItem.ProcSpellID = sourceItem.ProcSpellID;
            reforgedItem.ProcSpellID1 = sourceItem.ProcSpellID1;
            reforgedItem.ProcChance = sourceItem.ProcChance;
            reforgedItem.PoisonCharges = sourceItem.PoisonCharges;
            reforgedItem.PoisonMaxCharges = sourceItem.PoisonMaxCharges;
            reforgedItem.PoisonSpellID = sourceItem.PoisonSpellID;
        }

        private static void ApplyStats(DbInventoryItem item, List<KeepReforgeStatLine> stats)
        {
            AssignStats(item, stats);
            item.Dirty = true;
            GameServer.Database.SaveObject(item);
        }

        private static void AssignStats(DbInventoryItem item, List<KeepReforgeStatLine> stats)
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
            item.ExtraBonusType = 0; item.ExtraBonus = 0;
            double utility = 0;
            foreach (KeepReforgeStatLine line in stats)
            {
                utility += GetUtility(line.property, line.value);
            }

            item.Utility = Math.Round(utility, 2);
        }

        private static void RefreshOrderStatus(DbKeepReforgeOrder order)
        {
            if (order == null || order.Status != (int)KeepReforgeOrderStatus.InProgress)
                return;

            AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(order.KeepId);
            FeedKeepReforges(keep);

            DateTime now = DateTime.UtcNow;
            if (order.CompletesAt <= now)
            {
                order.Status = (int)KeepReforgeOrderStatus.Complete;
                order.CompletesAt = now;
                NotifyOwner(order, $"{order.ItemName} has finished reforging at {order.KeepName}. Return to the keep while your realm holds it to claim the item.");
                GameServer.Database.SaveObject(order);
            }
        }

        private static void ApplyReforgeProcUpgrade(DbInventoryItem item)
        {
            if (item == null)
                return;

            if (item.MaxCharges > 0 || item.Charges > 0 || item.MaxCharges1 > 0 || item.Charges1 > 0)
            {
                item.MaxCharges = GetUpgradedReforgeMaxCharges(item.MaxCharges);
                item.MaxCharges1 = GetUpgradedReforgeMaxCharges(item.MaxCharges1);
            }
            else if (item.ProcSpellID > 0 || item.ProcSpellID1 > 0)
            {
                item.ProcChance = GetUpgradedReforgeProcChance(item.ProcChance);
            }

            item.Dirty = true;
            GameServer.Database.SaveObject(item);
        }
    }
}
