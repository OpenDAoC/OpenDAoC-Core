using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.GS.Services;
using DOL.GS.Scripts;
using DOL.GS.SalvageCalc;
using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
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
    }

    public sealed class FrontierResourceInfo
    {
        public EFrontierResource kind { get; set; }
        public eRealm realm { get; set; }
        public string templateId { get; set; }
        public string name { get; set; }
        public int model { get; set; }
        public int itemModel { get; set; }
        public string description { get; set; }
    }

    /// <summary>
    /// The keep forge resources. The first three are gathered from frontier nodes and belong to a
    /// realm; Veil Dust comes from mainland kills and chests and belongs to none.
    /// </summary>
    public enum EFrontierResource
    {
        None = 0,
        AvalonHerbs = 1,
        RunicOre = 2,
        CelticLumber = 3,
        VeilDust = 4,
    }

    public sealed class FrontierResourceCounts
    {
        public int albion { get; set; }
        public int midgard { get; set; }
        public int hibernia { get; set; }
        public int veilDust { get; set; }
        public int total => albion + midgard + hibernia + veilDust;

        public int Get(EFrontierResource kind)
        {
            return kind switch
            {
                EFrontierResource.AvalonHerbs => albion,
                EFrontierResource.RunicOre => midgard,
                EFrontierResource.CelticLumber => hibernia,
                EFrontierResource.VeilDust => veilDust,
                _ => 0,
            };
        }

        public void Add(EFrontierResource kind, int count)
        {
            switch (kind)
            {
                case EFrontierResource.AvalonHerbs:
                    albion += count;
                    break;
                case EFrontierResource.RunicOre:
                    midgard += count;
                    break;
                case EFrontierResource.CelticLumber:
                    hibernia += count;
                    break;
                case EFrontierResource.VeilDust:
                    veilDust += count;
                    break;
            }
        }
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
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly Dictionary<string, DbItemTemplate> _frontierResourceTemplates = new Dictionary<string, DbItemTemplate>();
        private static readonly object _frontierResourceTemplateLock = new object();
        private static readonly Dictionary<string, DbFrontierResourceStorage> _resourceStorages = new Dictionary<string, DbFrontierResourceStorage>();
        private static readonly object _resourceStorageLock = new object();

        public const int MaxLines = 10;
        public const int NearbyKeepRadius = 4500;
        public const int ActiveReforgeHours = 8;
        public const int InactiveReforgeHours = 16;
        public const int ReforgeHours = ActiveReforgeHours;
        public const int CrafterBountyReward = 500;
        public const int CrafterSkillReward = 5;
        public const int CrafterMaterialCost = 0;
        public const int InitiationSeconds = 10;
        public const int FrontierResourceCarryCap = 10;

        /// <summary>
        /// The stack size the frontier resource item templates are built with. It has to cover the
        /// largest cap any player can reach, or a bonus holder could not stack what they may carry:
        /// the standing cap of 20 with the ten above the base scaled by four enemy relics.
        /// </summary>
        public const int MaxFrontierResourceCarryCap = 28;

        /// <summary>
        /// How many of each frontier resource this player may carry. Realm standing raises the cap
        /// as an absolute total, not as a delta on the base, and the realm's relics scale only what
        /// that total adds above the base. Veil Dust is not capped.
        /// </summary>
        public static int GetFrontierResourceCarryCap(GamePlayer player)
        {
            if (player != null
                && RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.ResourceCarryCap, value: out double standingCap))
            {
                int cap = RelicBonusPolicy.GetResourceCarryCap(
                    baseCap: FrontierResourceCarryCap,
                    standingCap: (int) standingCap,
                    factor: RelicMgr.GetStandingFactor(player.Realm));

                return Math.Clamp(cap, FrontierResourceCarryCap, MaxFrontierResourceCarryCap);
            }

            return FrontierResourceCarryCap;
        }

        /// <summary>Whether a resource is limited by the carry cap at all.</summary>
        public static bool IsCarryCapped(EFrontierResource kind)
        {
            return kind is EFrontierResource.AvalonHerbs or EFrontierResource.RunicOre or EFrontierResource.CelticLumber;
        }

        public const int RealmResourcesPerSet = 5;
        public const int ResourceBountyRewardPerResource = 10;
        private const int ResourceRewardBatchSize = 5;
        public const int FeedBlocksRequired = 0;
        public const int ResourceTimeReductionSeconds = 15 * 60;
        public const int ResourceContributionPoints = 10;
        private const string StoredItemOwnerPrefix = "keep_reforge:";
        private const string LocalResourceOwnerPrefix = "keep_reforge_resource:";
        public const string SharedResourceMarker = "keep_reforge_resource";
        internal const string GatherResourceCreator = "frontier_supply_resource";
        private const string StorageTypeKeep = "keep";
        private const string StorageTypeCamp = "camp";
        private const string InitiationTimerProperty = "BLACKTHORN_KEEP_REFORGE_INITIATION";
        // Requests load a fresh DbKeepReforgeOrder from the database, so the order row is
        // guarded by a per-order lock rather than by locking the object itself.
        private static readonly ConcurrentDictionary<string, object> OrderLocks = new(StringComparer.Ordinal);
        private const string ResourceTaskProgressKey = "FrontierResourceDelivery";
        private const string CampCollectedProgressKey = "FrontierCampCollected";
        private const string FrontierResourceDescription = "These frontier-won supplies are pledged to the keep forge. Use this resource at a keep lord to reforge an item.";
        private const string VeilDustDescription = "These mainland-won supplies are pledged to the keep forge. Use this resource at a keep lord to reforge an item or extract an item pattern.";
        public const string VeilDustTemplateId = "dbe_948376";
        public const string VeilDustName = "Veil Dust";
        private const int VeilDustItemModel = 541;
        private const string KeepReforgeBreadcrumb = "Keep Reforged";
        private const string KeepReforgeCreatorPrefix = "Reforged at ";
        private const string KeepReforgeDescriptionPrefix = "Reforged in ";
        private const string NotExposedError = "This keep is not Exposed. You can only retrieve items here.";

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

        private static readonly FrontierResourceInfo AvalonHerbsInfo = new() { kind = EFrontierResource.AvalonHerbs, realm = eRealm.Albion, templateId = "frontier_avalon_herbs", name = "Avalon Herbs", model = 3512, itemModel = 535, description = FrontierResourceDescription };
        private static readonly FrontierResourceInfo RunicOreInfo = new() { kind = EFrontierResource.RunicOre, realm = eRealm.Midgard, templateId = "frontier_runic_ore", name = "Runic Ore", model = 3544, itemModel = 514, description = FrontierResourceDescription };
        private static readonly FrontierResourceInfo CelticLumberInfo = new() { kind = EFrontierResource.CelticLumber, realm = eRealm.Hibernia, templateId = "frontier_celtic_lumber", name = "Celtic Lumber", model = 3853, itemModel = 520, description = FrontierResourceDescription };
        private static readonly FrontierResourceInfo VeilDustInfo = new() { kind = EFrontierResource.VeilDust, realm = eRealm.None, templateId = VeilDustTemplateId, name = VeilDustName, model = VeilDustItemModel, itemModel = VeilDustItemModel, description = VeilDustDescription };

        /// <summary>Every keep forge resource, in the order the reforge and extraction costs list them.</summary>
        public static readonly EFrontierResource[] AllFrontierResources =
        [
            EFrontierResource.AvalonHerbs,
            EFrontierResource.RunicOre,
            EFrontierResource.CelticLumber,
            EFrontierResource.VeilDust,
        ];

        public static FrontierResourceInfo GetFrontierResourceInfo(EFrontierResource kind)
        {
            return kind switch
            {
                EFrontierResource.RunicOre => RunicOreInfo,
                EFrontierResource.CelticLumber => CelticLumberInfo,
                EFrontierResource.VeilDust => VeilDustInfo,
                _ => AvalonHerbsInfo,
            };
        }

        public static FrontierResourceInfo GetFrontierResourceInfo(eRealm realm)
        {
            return GetFrontierResourceInfo(GetFrontierResourceKind(realm));
        }

        public static EFrontierResource GetFrontierResourceKind(eRealm realm)
        {
            return realm switch
            {
                eRealm.Midgard => EFrontierResource.RunicOre,
                eRealm.Hibernia => EFrontierResource.CelticLumber,
                _ => EFrontierResource.AvalonHerbs,
            };
        }

        public static EFrontierResource GetFrontierResourceKind(DbInventoryItem item)
        {
            return GetFrontierResourceKind(item?.Id_nb);
        }

        public static EFrontierResource GetFrontierResourceKind(string templateId)
        {
            if (string.IsNullOrEmpty(templateId))
                return EFrontierResource.None;

            if (string.Equals(templateId, RunicOreInfo.templateId, StringComparison.Ordinal))
                return EFrontierResource.RunicOre;
            if (string.Equals(templateId, CelticLumberInfo.templateId, StringComparison.Ordinal))
                return EFrontierResource.CelticLumber;
            if (string.Equals(templateId, AvalonHerbsInfo.templateId, StringComparison.Ordinal))
                return EFrontierResource.AvalonHerbs;
            if (string.Equals(templateId, VeilDustInfo.templateId, StringComparison.Ordinal))
                return EFrontierResource.VeilDust;

            return EFrontierResource.None;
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

        /// <summary>
        /// How long a reforge takes. The crafter who starts it may hold a realm standing bonus that
        /// shortens it, so the duration is resolved from whoever actually begins the work.
        /// </summary>
        public static int GetReforgeDurationHours(AbstractGameKeep keep, GamePlayer crafter = null)
        {
            int hours = IsActiveReforgeKeep(keep) ? ActiveReforgeHours : InactiveReforgeHours;

            if (crafter != null
                && RealmStandingBonusMgr.IsEligibleFor(player: crafter, bonus: EStandingBonus.ReforgeDuration, value: out double standingDuration))
            {
                hours = (int) Math.Round(hours * standingDuration);
            }

            return Math.Max(1, hours);
        }

        public static bool IsFrontierResource(DbInventoryItem item)
        {
            return GetFrontierResourceKind(item) != EFrontierResource.None;
        }

        /// <summary>
        /// The realm a resource is gathered in, or <see cref="eRealm.None"/> for Veil Dust, which
        /// has no frontier home and so never takes part in realm keyed storage or delivery.
        /// </summary>
        public static eRealm GetFrontierResourceRealm(DbInventoryItem item)
        {
            EFrontierResource kind = GetFrontierResourceKind(item);
            return kind == EFrontierResource.None ? eRealm.None : GetFrontierResourceInfo(kind).realm;
        }

        public static DbItemTemplate EnsureFrontierResourceTemplate(eRealm realm)
        {
            return EnsureFrontierResourceTemplate(GetFrontierResourceKind(realm));
        }

        public static DbItemTemplate EnsureFrontierResourceTemplate(EFrontierResource kind)
        {
            FrontierResourceInfo info = GetFrontierResourceInfo(kind);

            lock (_frontierResourceTemplateLock)
            {
                if (_frontierResourceTemplates.TryGetValue(info.templateId, out DbItemTemplate cached))
                    return cached;

                DbItemTemplate ensured = EnsureFrontierResourceTemplate(info);

                if (ensured != null)
                    _frontierResourceTemplates[info.templateId] = ensured;

                return ensured;
            }
        }

        private static DbItemTemplate EnsureFrontierResourceTemplate(FrontierResourceInfo info)
        {
            List<DbItemTemplate> matches = GameServer.Database.SelectObjects<DbItemTemplate>(DB.Column("Id_nb").IsEqualTo(info.templateId));
            DbItemTemplate existing = matches.Count > 0 ? matches[0] : null;
            if (existing != null)
            {
                bool changed = false;

                void UpdateIfNeeded<T>(T current, T expected, Action<T> apply)
                {
                    if (EqualityComparer<T>.Default.Equals(current, expected))
                        return;

                    apply(expected);
                    changed = true;
                }

                existing.AllowUpdate = true;
                try
                {
                    UpdateIfNeeded(existing.Model, info.itemModel, value => existing.Model = value);
                    // A capped resource must stack to exactly its top cap; an uncapped one keeps
                    // whatever stack size the template was authored with.
                    if (IsCarryCapped(info.kind))
                        UpdateIfNeeded(existing.MaxCount, MaxFrontierResourceCarryCap, value => existing.MaxCount = value);
                    UpdateIfNeeded(existing.PackSize, 1, value => existing.PackSize = value);
                    UpdateIfNeeded(existing.Object_Type, (int)eObjectType.GenericItem, value => existing.Object_Type = value);
                    UpdateIfNeeded(existing.Item_Type, (int)eInventorySlot.FirstBackpack, value => existing.Item_Type = value);
                    UpdateIfNeeded(existing.Realm, (int)info.realm, value => existing.Realm = value);
                    UpdateIfNeeded(existing.IsPickable, true, value => existing.IsPickable = value);
                    UpdateIfNeeded(existing.Description ?? string.Empty, info.description, value => existing.Description = value);

                    if (changed && !GameServer.Database.SaveObject(existing))
                    {
                        log.Error($"Could not update the frontier resource template. (TemplateId: {info.templateId})");
                        return null;
                    }
                }
                finally
                {
                    existing.AllowUpdate = false;
                }

                if (changed)
                    GameServer.Database.UpdateInCache<DbItemTemplate>(info.templateId);

                return existing;
            }

            // Only the realm resources are code owned; Veil Dust is authored in the database.
            if (!IsCarryCapped(info.kind))
            {
                log.Error($"The {info.name} template is missing from the database. (TemplateId: {info.templateId})");
                return null;
            }

            DbItemTemplate item = new()
            {
                Id_nb = info.templateId,
                Name = info.name,
                Level = 1,
                Model = info.itemModel,
                MaxCount = MaxFrontierResourceCarryCap,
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
                Description = info.description,
            };

            if (!GameServer.Database.AddObject(item) || !item.IsPersisted)
            {
                log.Error($"Could not create the frontier resource template. (TemplateId: {info.templateId})");
                return null;
            }

            GameServer.Database.UpdateInCache<DbItemTemplate>(info.templateId);
            return item;
        }

        /// <summary>
        /// Realm resources carried, for delivery tasks and bounties. Veil Dust is not deliverable,
        /// so it is left out.
        /// </summary>
        public static int CountCarriedFrontierResources(GamePlayer player)
        {
            if (player?.Inventory == null)
                return 0;

            int count = 0;
            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (GetFrontierResourceRealm(item) != eRealm.None)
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
                EFrontierResource kind = GetFrontierResourceKind(item);
                if (kind != EFrontierResource.None)
                    counts.Add(kind, Math.Max(1, item.Count));
            }

            return counts;
        }

        /// <summary>
        /// Whether the player carries at least <paramref name="perRealm"/> of every keep forge
        /// resource, Veil Dust included. A cost is always paid in complete sets, one of each kind.
        /// </summary>
        public static bool HasFrontierResourceSet(GamePlayer player, int perRealm)
        {
            if (perRealm <= 0)
                return true;

            FrontierResourceCounts counts = GetCarriedResourceCounts(player);
            foreach (EFrontierResource kind in AllFrontierResources)
            {
                if (counts.Get(kind) < perRealm)
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Destroys <paramref name="perRealm"/> of each keep forge resource from the player's
        /// backpack. Unlike a turn in, the resources are spent rather than stored, so nothing is
        /// credited anywhere. Nothing is removed unless the full set is present.
        /// </summary>
        public static bool TrySpendFrontierResourceSet(GamePlayer player, int perRealm)
        {
            if (perRealm <= 0)
                return true;

            if (player?.Inventory == null || !HasFrontierResourceSet(player, perRealm))
                return false;

            Dictionary<EFrontierResource, int> remaining = new();
            foreach (EFrontierResource kind in AllFrontierResources)
                remaining[kind] = perRealm;

            List<DbInventoryItem> resources = new();
            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (IsFrontierResource(item))
                    resources.Add(item);
            }

            foreach (DbInventoryItem item in resources)
            {
                EFrontierResource kind = GetFrontierResourceKind(item);
                if (!remaining.TryGetValue(kind, out int needed) || needed <= 0)
                    continue;

                int take = Math.Min(needed, Math.Max(1, item.Count));
                player.Inventory.RemoveCountFromStack(item, take);
                remaining[kind] = needed - take;
            }

            return true;
        }

        public static bool WouldExceedFrontierResourceCarryCap(
            IEnumerable<DbInventoryItem> carriedItems,
            IEnumerable<DbInventoryItem> outgoingItems,
            IEnumerable<DbInventoryItem> incomingItems,
            out EFrontierResource resource,
            out int finalCount,
            int carryCap = FrontierResourceCarryCap)
        {
            FrontierResourceCounts counts = new();
            ApplyResourceDelta(counts, carriedItems, 1);
            ApplyResourceDelta(counts, outgoingItems, -1);
            FrontierResourceCounts incomingCounts = new();
            ApplyResourceDelta(incomingCounts, incomingItems, 1);

            foreach (EFrontierResource kind in AllFrontierResources)
            {
                // A reduced cap must not block trades that receive no resource of this kind.
                int incomingCount = incomingCounts.Get(kind);
                if (!IsCarryCapped(kind) || incomingCount == 0)
                    continue;

                int count = counts.Get(kind) + incomingCount;
                if (count > carryCap)
                {
                    resource = kind;
                    finalCount = count;
                    return true;
                }
            }

            resource = EFrontierResource.None;
            finalCount = 0;
            return false;
        }

        public static bool TryGiveFrontierResource(GamePlayer player, int amount, out int given)
        {
            eRealm resourceRealm = player?.Realm ?? eRealm.None;
            return TryGiveFrontierResource(player, resourceRealm, amount, out given);
        }

        public static bool TryGiveFrontierResource(GamePlayer player, eRealm resourceRealm, int amount, out int given)
        {
            return TryGiveFrontierResource(player, GetFrontierResourceKind(resourceRealm), amount, out given);
        }

        /// <summary>
        /// Hands the player up to <paramref name="amount"/> of a resource, stopping at their carry
        /// cap. Returns false when nothing at all could be given.
        /// </summary>
        public static bool TryGiveFrontierResource(GamePlayer player, EFrontierResource kind, int amount, out int given)
        {
            given = 0;
            if (player?.Inventory == null || amount <= 0 || kind == EFrontierResource.None)
                return false;

            FrontierResourceInfo info = GetFrontierResourceInfo(kind);
            int toGive = amount;
            if (IsCarryCapped(kind))
            {
                int carryCap = GetFrontierResourceCarryCap(player);
                toGive = Math.Min(carryCap - GetCarriedFrontierResourceCount(player, kind), amount);
                if (toGive <= 0)
                {
                    player.Out.SendMessage($"You can only carry {carryCap} {info.name} at a time.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }
            }

            DbItemTemplate template = EnsureFrontierResourceTemplate(kind);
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

        public static int GetCarriedFrontierResourceCount(GamePlayer player, EFrontierResource kind)
        {
            if (player?.Inventory == null || kind == EFrontierResource.None)
                return 0;

            int count = 0;
            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (GetFrontierResourceKind(item) == kind)
                {
                    count += Math.Max(1, item.Count);
                }
            }

            return count;
        }

        internal static bool CanReceiveFrontierResourcesFromVault(GamePlayer player, DbInventoryItem incoming, int count, DbInventoryItem outgoing = null)
        {
            EFrontierResource kind = GetFrontierResourceKind(incoming);
            if (!IsCarryCapped(kind) || count <= 0)
                return true;

            int carried = GetCarriedFrontierResourceCount(player, kind);
            if (GetFrontierResourceKind(outgoing) == kind)
                carried -= Math.Max(1, outgoing.Count);

            int cap = GetFrontierResourceCarryCap(player);
            if (carried + count <= cap)
                return true;

            player.Out.SendMessage($"You can only carry {cap} {GetFrontierResourceInfo(kind).name} at a time.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return false;
        }

        public static bool CanCarryFrontierResource(GamePlayer player, DbInventoryItem item, int count = 0)
        {
            EFrontierResource kind = GetFrontierResourceKind(item);
            if (!IsCarryCapped(kind))
                return true;

            int carried = GetCarriedFrontierResourceCount(player, kind);
            return carried + Math.Max(1, count > 0 ? count : item.Count) <= GetFrontierResourceCarryCap(player);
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

            int receiverCap = GetFrontierResourceCarryCap(receiver);
            foreach (EFrontierResource kind in AllFrontierResources)
            {
                if (!IsCarryCapped(kind) || counts.Get(kind) <= receiverCap)
                    continue;

                FrontierResourceInfo info = GetFrontierResourceInfo(kind);
                error = $"{receiver.Name} can only carry {receiverCap} {info.name} at a time.";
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
                EFrontierResource kind = GetFrontierResourceKind(item);
                if (kind == EFrontierResource.None)
                    continue;

                counts.Add(kind, Math.Max(1, item.Count) * multiplier);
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

            // Battleground central keeps use the same keep/lord infrastructure as
            // frontier keeps, but they are not valid keep-reforge locations.
            if (GameServer.KeepManager.GetBattleground(player.CurrentRegionID) != null)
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

        public static void RecordStorageTurnIn(GamePlayer player, eRealm resourceRealm, int turnedIn, int unrewarded, AbstractGameKeep keep, GameSupplyCamp camp)
        {
            if (player is not BTPlayer btPlayer || turnedIn <= 0 || (keep == null && camp == null))
                return;

            int albion = resourceRealm == eRealm.Albion ? turnedIn : 0;
            int midgard = resourceRealm == eRealm.Midgard ? turnedIn : 0;
            int hibernia = resourceRealm == eRealm.Hibernia ? turnedIn : 0;
            int rewarded = turnedIn - unrewarded;

            AwardResourceContribution(btPlayer, rewarded);
            AwardResourceTaskCompletions(btPlayer, rewarded, keep != null ? StorageTypeKeep : StorageTypeCamp, keep?.KeepID ?? camp.CampID);
            AuditLogService.Record(btPlayer, AuditLogService.KeepReforgeResourcesTurnedIn, new
            {
                player = AuditLogService.SnapshotPlayer(btPlayer),
                deliveryTarget = keep != null ? "keep" : "camp",
                keep = keep != null ? SnapshotKeep(keep) : null,
                camp = camp == null ? null : new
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
                unrewarded,
            });
        }

        public static void RecordCampCollection(GamePlayer player, GameSupplyCamp camp, int albion, int midgard, int hibernia)
        {
            if (player == null || camp == null || albion + midgard + hibernia <= 0)
                return;

            DbCharacterXTaskProgress progress = GetResourceTaskProgress(player, true, CampCollectedProgressKey);
            Dictionary<string, int> collected = ReadCampCollected(progress);
            AddCampCollected(collected, camp.CampID, eRealm.Albion, albion);
            AddCampCollected(collected, camp.CampID, eRealm.Midgard, midgard);
            AddCampCollected(collected, camp.CampID, eRealm.Hibernia, hibernia);
            SaveCampCollected(progress, collected);
        }

        public static int TakeUnrewardedCampTurnIn(GamePlayer player, eRealm resourceRealm, int carriedBefore, int turnedIn, AbstractGameKeep keep, GameSupplyCamp camp)
        {
            camp ??= keep != null ? SupplyCampService.Instance.GetCampLinkedToKeep(keep.KeepID) : null;

            if (player == null || camp == null || turnedIn <= 0)
                return 0;

            DbCharacterXTaskProgress progress = GetResourceTaskProgress(player, false, CampCollectedProgressKey);

            if (progress == null)
                return 0;

            Dictionary<string, int> collected = ReadCampCollected(progress);
            string key = GetCampCollectedKey(camp.CampID, resourceRealm);

            if (!collected.TryGetValue(key, out int pending))
                return 0;

            pending = Math.Min(pending, carriedBefore);
            int unrewarded = Math.Min(turnedIn, pending);
            SetCampCollected(collected, key, pending - unrewarded);
            SaveCampCollected(progress, collected);

            if (unrewarded > 0)
                player.Out.SendMessage($"{(unrewarded < turnedIn ? $"{unrewarded} of these" : "These")} resources came from {camp.CampName}'s own supply and earn no rewards.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            return unrewarded;
        }

        private static string GetCampCollectedKey(int campId, eRealm resourceRealm)
        {
            return $"{campId}:{resourceRealm}";
        }

        private static void AddCampCollected(Dictionary<string, int> collected, int campId, eRealm resourceRealm, int amount)
        {
            string key = GetCampCollectedKey(campId, resourceRealm);
            SetCampCollected(collected, key, (collected.TryGetValue(key, out int current) ? current : 0) + amount);
        }

        private static void SetCampCollected(Dictionary<string, int> collected, string key, int value)
        {
            if (value > 0)
                collected[key] = value;
            else
                collected.Remove(key);
        }

        private static Dictionary<string, int> ReadCampCollected(DbCharacterXTaskProgress progress)
        {
            if (string.IsNullOrWhiteSpace(progress?.Progress))
                return new();

            try
            {
                return JsonConvert.DeserializeObject<Dictionary<string, int>>(progress.Progress) ?? new();
            }
            catch
            {
                return new();
            }
        }

        private static void SaveCampCollected(DbCharacterXTaskProgress progress, Dictionary<string, int> collected)
        {
            if (collected.Count == 0)
            {
                GameServer.Database.DeleteObject(progress);
                return;
            }

            progress.Progress = JsonConvert.SerializeObject(collected);
            GameServer.Database.SaveObject(progress);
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
                current = Math.Min(GetFrontierResourceCarryCap(player), CountCarriedFrontierResources(player)),
                target = GetFrontierResourceCarryCap(player),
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

            if (item.IsCrafted)
            {
                error = "Crafted items cannot be reforged";
                return false;
            }

            return IsEligible(
                objectType: item.Object_Type,
                stacked: IsStacked(item: item),
                storedUtility: GetItemUtility(item: item),
                error: out error);
        }

        /// <summary>A stack, or an item that stacks: never reforgeable.</summary>
        public static bool IsStacked(DbInventoryItem item)
        {
            return item.Count > 1 || item.IsStackable;
        }

        /// <summary>
        /// Whether an item described by these properties can be reforged at all. Every reforge check runs this,
        /// whether it holds the item or only a record of it.
        /// </summary>
        public static bool IsEligible(int objectType, bool stacked, double storedUtility, out string error)
        {
            error = null;
            if (stacked)
            {
                error = "Stacked items cannot be reforged";
                return false;
            }

            if (!IsReforgeableObjectType(objectType: objectType))
            {
                error = "That item type cannot be reforged";
                return false;
            }

            if (storedUtility <= 0)
            {
                error = "That item has no utility to rebuild";
                return false;
            }

            return true;
        }

        public static bool IsReforgeableObjectType(int objectType)
        {
            return GlobalConstants.IsWeapon(objectType)
                || GlobalConstants.IsArmor(objectType)
                || GlobalConstants.IsInstrument(objectType);
        }

        public static KeepReforgeValidationResult ValidateStats(DbInventoryItem item, IEnumerable<KeepReforgeStatLine> requestedStats)
        {
            if (!IsEligibleItem(item, out string error))
                return Error(error: error);

            return ValidateStats(
                objectType: item.Object_Type,
                stacked: IsStacked(item: item),
                storedUtility: GetItemUtility(item: item),
                itemLevel: item.Level,
                currentStats: GetCurrentStatLines(item: item),
                requestedStats: requestedStats);
        }

        /// <summary>
        /// Checks requested stats against an item described by its properties and reforgeable lines, for callers
        /// holding a record of an item rather than the item itself. It runs the same eligibility and stat rules
        /// as a keep forge order. Kept lines in the request are skipped: a reforge carries the item's own over.
        /// </summary>
        public static KeepReforgeValidationResult ValidateStats(int objectType, bool stacked, double storedUtility, int itemLevel, IReadOnlyCollection<KeepReforgeStatLine> currentStats, IEnumerable<KeepReforgeStatLine> requestedStats)
        {
            if (!IsEligible(objectType: objectType, stacked: stacked, storedUtility: storedUtility, error: out string itemError))
                return Error(error: itemError);

            double utilityBudget = GetReforgeUtilityBudget(storedUtility: storedUtility, currentStats: currentStats);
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
                    if (line == null || line.property <= 0 || line.value <= 0 || IsKeptLine(property: line.property, value: line.value))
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

                int cap = GetLineCap(property: (eProperty)line.property, itemLevel: itemLevel);
                if (line.value > cap)
                    return Error($"{SkillBase.GetPropertyName((eProperty)line.property)} is capped at {cap} on this item");
            }

            int originalSlotCount = currentStats.Count;
            if (stats.Count > originalSlotCount)
                return Error($"This item can only be reforged with {originalSlotCount} stat line{(originalSlotCount == 1 ? string.Empty : "s")}, matching its original slots");

            double originalUtility = utilityBudget;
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

            if (!ExposedKeepService.Instance.IsExposed(keep, player.Realm))
            {
                error = NotExposedError;
                return null;
            }

            DbInventoryItem item = FindBackpackItem(player, itemObjectId);
            if (item == null)
            {
                error = "The selected item must be in your backpack";
                return null;
            }

            if (QuestItemProtection.IsProtected(item))
            {
                error = "Quest items cannot be placed into a reforge order";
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

            if (!StoreItemForOrder(item))
            {
                if (log.IsErrorEnabled)
                    log.Error($"Could not persist the reforge item. (Player: {player.Name}) (OrderId: {orderId}) (ObjectId: {item.ObjectId}) (IsPersisted: {item.IsPersisted})");

                if (!player.Inventory.AddItem((eInventorySlot)originalSlot, item))
                    player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, item);

                error = "Could not store the item for reforging";
                return null;
            }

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
                RequiredMaterialId = string.Empty,
                RequiredMaterialName = string.Empty,
                MaterialsRequired = CrafterMaterialCost,
                MaterialsDeposited = CrafterMaterialCost,
                AlbionResourcesRequired = RealmResourcesPerSet,
                MidgardResourcesRequired = RealmResourcesPerSet,
                HiberniaResourcesRequired = RealmResourcesPerSet,
                VeilDustResourcesRequired = RealmResourcesPerSet,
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
                    count = CrafterMaterialCost,
                },
                requiredResources = SnapshotResourceCounts(order.AlbionResourcesRequired, order.MidgardResourcesRequired, order.HiberniaResourcesRequired, order.VeilDustResourcesRequired),
            });
            SpawnFrontierResourcesForOrder(keep);
            player.Out.SendMessage($"{order.ItemName} is locked in {keep.Name}. You can keep adjusting the draft stats until a crafter starts the reforge. Add {FormatResourceCounts(RealmResourcesPerSet, RealmResourcesPerSet, RealmResourcesPerSet, RealmResourcesPerSet, useAnd: true)}, then a crafter can begin the reforge. Final stats are chosen after the work completes.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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

        public static bool DepositMaterials(BTPlayer player, string orderId, out string error, FrontierResourceCounts resources = null, string timerVersion = null)
        {
            // Read, validate and save the order under its lock so a repeated request sees the
            // timer version written by the first one.
            lock (GetOrderLock(orderId))
                return DepositMaterialsCore(player, orderId, out error, resources, timerVersion);
        }

        private static object GetOrderLock(string orderId)
        {
            return OrderLocks.GetOrAdd(orderId ?? string.Empty, static _ => new object());
        }

        private static bool DepositMaterialsCore(BTPlayer player, string orderId, out string error, FrontierResourceCounts resources, string timerVersion)
        {
            error = null;
            if (!IsEnabled)
            {
                error = "Keep reforging is not enabled.";
                return false;
            }

            DbKeepReforgeOrder order = GetOrder(orderId);
            bool requireExposed = order?.Status == (int)KeepReforgeOrderStatus.InProgress;
            if (!CanUseOrderAtCurrentKeep(player, order, requireExposed, out error))
                return false;

            if (resources != null && order.Status != (int)KeepReforgeOrderStatus.InProgress)
            {
                error = "That order is no longer accepting acceleration resources. Refresh the forge.";
                return false;
            }

            if (order.Status is not (int)KeepReforgeOrderStatus.AwaitingMaterials
                and not (int)KeepReforgeOrderStatus.ReadyForCrafter
                and not (int)KeepReforgeOrderStatus.InProgress)
            {
                error = "That order is not accepting resources";
                return false;
            }

            if (order.Status == (int)KeepReforgeOrderStatus.InProgress)
            {
                // Hold the inventory lock only while checking and removing the selected stacks;
                // rewards, notifications and the database save run after it is released.
                int turnedIn;
                int albion;
                int midgard;
                int hibernia;
                lock (player.Inventory.Lock)
                {
                    if (!ValidateTimerResourceSelection(order, resources, timerVersion, GetCarriedResourceCounts(player), out error))
                        return false;

                    turnedIn = TakeCarriedResourcesForTimer(player, resources, out albion, out midgard, out hibernia);
                }

                if (turnedIn <= 0)
                {
                    error = "No selected frontier resources could be deposited.";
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
                AwardReforgeContributionStanding(player, order);
                return true;
            }

            int deposited = DepositCarriedResourcesIntoOrder(player, order, out int albionDeposited, out int midgardDeposited, out int hiberniaDeposited, out int veilDustDeposited);
            if (deposited <= 0)
            {
                int albNeed = Math.Max(0, order.AlbionResourcesRequired - order.AlbionResourcesStored);
                int midNeed = Math.Max(0, order.MidgardResourcesRequired - order.MidgardResourcesStored);
                int hibNeed = Math.Max(0, order.HiberniaResourcesRequired - order.HiberniaResourcesStored);
                int dustNeed = Math.Max(0, order.VeilDustResourcesRequired - order.VeilDustResourcesStored);
                error = $"This order still needs {FormatResourceCounts(albNeed, midNeed, hibNeed, dustNeed, useAnd: true)}.";
                return false;
            }

            AbstractGameKeep currentKeep = GetNearbyFriendlyKeep(player);
            AuditLogService.Record(player, AuditLogService.KeepReforgeResourcesDeposited, new
            {
                player = AuditLogService.SnapshotPlayer(player),
                order = SnapshotOrder(order),
                deliveryTarget = "keepLord",
                keep = SnapshotKeep(currentKeep),
                phase = "initial",
                resources = SnapshotResourceCounts(albionDeposited, midgardDeposited, hiberniaDeposited, veilDustDeposited),
                totalDeposited = deposited,
                storedResources = SnapshotResourceCounts(order.AlbionResourcesStored, order.MidgardResourcesStored, order.HiberniaResourcesStored, order.VeilDustResourcesStored),
                requiredResources = SnapshotResourceCounts(order.AlbionResourcesRequired, order.MidgardResourcesRequired, order.HiberniaResourcesRequired, order.VeilDustResourcesRequired),
            });
            player.Out.SendMessage($"You add {deposited} frontier resources to {order.ItemName}: {FormatResourceCounts(albionDeposited, midgardDeposited, hiberniaDeposited, veilDustDeposited)}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            AwardReforgeContributionStanding(player, order);

            if (OrderHasInitialResources(order))
            {
                order.Status = (int)KeepReforgeOrderStatus.ReadyForCrafter;
                GameServer.Database.SaveObject(order);
                player.Out.SendMessage($"{order.ItemName} has all frontier resources. A {CraftingMgr.GetSkillFriendlyName((eCraftingSkill)order.RequiredCraftSkill)} crafter can now start it.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                NotifyOwnerExcept(order, $"{order.ItemName} is ready for a crafter at {order.KeepName}.", player.ObjectId);
                return true;
            }

            return true;
        }

        internal static bool CanDepositResources(KeepReforgeOrderStatus status, bool needsStartResources, bool atExposedKeep)
        {
            return status == KeepReforgeOrderStatus.InProgress
                ? atExposedKeep
                : status is KeepReforgeOrderStatus.AwaitingMaterials or KeepReforgeOrderStatus.ReadyForCrafter
                    && needsStartResources;
        }

        private static bool NeedsRealmResources(DbKeepReforgeOrder order)
        {
            return order.AlbionResourcesStored < order.AlbionResourcesRequired
                || order.MidgardResourcesStored < order.MidgardResourcesRequired
                || order.HiberniaResourcesStored < order.HiberniaResourcesRequired;
        }

        public static bool DepositKeepStorage(BTPlayer player, string orderId, out string error)
        {
            lock (GetOrderLock(orderId))
                return DepositKeepStorageCore(player, orderId, out error);
        }

        private static bool DepositKeepStorageCore(BTPlayer player, string orderId, out string error)
        {
            error = null;
            if (!IsEnabled)
            {
                error = "Keep reforging is not enabled.";
                return false;
            }

            DbKeepReforgeOrder order = GetOrder(orderId);
            bool requireExposed = order?.Status == (int)KeepReforgeOrderStatus.InProgress;
            if (!CanUseOrderAtCurrentKeep(player, order, requireExposed, out error))
                return false;

            AbstractGameKeep keep = GetNearbyFriendlyKeep(player);
            if (order.Status == (int)KeepReforgeOrderStatus.InProgress
                || !CanDepositResources((KeepReforgeOrderStatus)order.Status, NeedsRealmResources(order), ExposedKeepService.Instance.IsExposed(keep, player.Realm)))
            {
                error = "That order does not need resources from keep storage";
                return false;
            }

            if (!FrontierResourceStore.CanUseForReforge(player, keep))
            {
                error = $"You may not use {keep.Name}'s resource storage";
                return false;
            }

            int albion = FrontierResourceStore.ConsumeKeepRealm(keep, eRealm.Albion, Math.Min(RealmResourcesPerSet, order.AlbionResourcesRequired - order.AlbionResourcesStored));
            int midgard = FrontierResourceStore.ConsumeKeepRealm(keep, eRealm.Midgard, Math.Min(RealmResourcesPerSet, order.MidgardResourcesRequired - order.MidgardResourcesStored));
            int hibernia = FrontierResourceStore.ConsumeKeepRealm(keep, eRealm.Hibernia, Math.Min(RealmResourcesPerSet, order.HiberniaResourcesRequired - order.HiberniaResourcesStored));
            int deposited = albion + midgard + hibernia;
            if (deposited <= 0)
            {
                error = $"{keep.Name}'s storage has none of the resources this order needs.";
                return false;
            }

            order.AlbionResourcesStored += albion;
            order.MidgardResourcesStored += midgard;
            order.HiberniaResourcesStored += hibernia;
            GameServer.Database.SaveObject(order);

            AuditLogService.Record(player, AuditLogService.KeepReforgeResourcesDeposited, new
            {
                player = AuditLogService.SnapshotPlayer(player),
                order = SnapshotOrder(order),
                deliveryTarget = "keepStorage",
                keep = SnapshotKeep(keep),
                phase = "initial",
                resources = SnapshotResourceCounts(albion, midgard, hibernia),
                totalDeposited = deposited,
                storedResources = SnapshotResourceCounts(order.AlbionResourcesStored, order.MidgardResourcesStored, order.HiberniaResourcesStored, order.VeilDustResourcesStored),
                requiredResources = SnapshotResourceCounts(order.AlbionResourcesRequired, order.MidgardResourcesRequired, order.HiberniaResourcesRequired, order.VeilDustResourcesRequired),
            });
            player.Out.SendMessage($"You add {deposited} frontier resources from {keep.Name}'s storage to {order.ItemName}: {FormatResourceCounts(albion, midgard, hibernia)}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            if (OrderHasInitialResources(order))
            {
                order.Status = (int)KeepReforgeOrderStatus.ReadyForCrafter;
                GameServer.Database.SaveObject(order);
                player.Out.SendMessage($"{order.ItemName} has all frontier resources. A {CraftingMgr.GetSkillFriendlyName((eCraftingSkill)order.RequiredCraftSkill)} crafter can now start it.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                NotifyOwnerExcept(order, $"{order.ItemName} is ready for a crafter at {order.KeepName}.", player.ObjectId);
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
            error = null;
            if (!IsEnabled)
            {
                error = "Keep reforging is not enabled.";
                return false;
            }

            DbKeepReforgeOrder order = GetOrder(orderId);
            if (!CanUseOrderAtCurrentKeep(player, order, true, out error))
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

            AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(order.KeepId);
            if (!EnsureCapacityForStart(player, keep, order, out error))
                return false;

            order.Status = (int)KeepReforgeOrderStatus.Initiating;
            order.CrafterPlayerId = player.ObjectId;
            order.CrafterName = player.Name;
            order.RequiredMaterialId = string.Empty;
            order.RequiredMaterialName = string.Empty;
            order.MaterialsRequired = CrafterMaterialCost;
            order.MaterialsDeposited = CrafterMaterialCost;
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

            if (!CanUseOrderAtCurrentKeep(player, order, false, out error))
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
            });
            player.Out.SendMessage($"{reforgedItem.Name} has been reforged and returned to you.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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

        public static bool DebugGiveFrontierResources(BTPlayer player, EFrontierResource kind, int count, out string error)
        {
            error = null;
            if (player?.Inventory == null)
            {
                error = "Player inventory unavailable.";
                return false;
            }

            if (kind == EFrontierResource.None)
            {
                error = "Unknown keep forge resource.";
                return false;
            }

            count = Math.Clamp(count, 1, 200);
            DbItemTemplate template = EnsureFrontierResourceTemplate(kind);
            if (template == null)
            {
                error = "Could not create the resource item template.";
                return false;
            }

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
            order.VeilDustResourcesStored = Math.Max(order.VeilDustResourcesStored, order.VeilDustResourcesRequired);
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
            int durationHours = GetReforgeDurationHours(keep: keep, crafter: player);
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
            return GetBonusLines(item: item, reforgeableOnly: true);
        }

        /// <summary>
        /// Whether a reforge works with this bonus line. Kept lines (see <see cref="IsKeptLine"/>) carry over
        /// unchanged; any other line is dropped from a reforged item.
        /// </summary>
        public static bool IsReforgeableLine(int property, int value)
        {
            return property > 0 && value > 0 && IsAllowedProperty((eProperty)property);
        }

        /// <summary>
        /// Whether a reforge carries this bonus line over unchanged. Focus lines are worth no utility, so a
        /// reforge has nothing to trade them for and leaves them on the item as they are.
        /// </summary>
        public static bool IsKeptLine(int property, int value)
        {
            return property > 0 && value > 0 && SkillBase.CheckPropertyType(prop: (eProperty)property, type: ePropertyType.Focus);
        }

        /// <summary>The item's lines a reforge carries over unchanged, in slot order.</summary>
        public static List<KeepReforgeStatLine> GetKeptLines(DbInventoryItem item)
        {
            return GetBonusLines(item: item, include: IsKeptLine);
        }

        /// <summary>
        /// Reads the item's bonus lines in slot order. With <paramref name="reforgeableOnly"/> it keeps
        /// only the positive lines a reforge works with; otherwise every non-zero bonus, negatives included.
        /// </summary>
        public static List<KeepReforgeStatLine> GetBonusLines(DbInventoryItem item, bool reforgeableOnly)
        {
            return GetBonusLines(item: item, include: reforgeableOnly ? IsReforgeableLine : null);
        }

        private static List<KeepReforgeStatLine> GetBonusLines(DbInventoryItem item, Func<int, int, bool> include)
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
                if (property <= 0 || value == 0)
                    return;

                if (include == null || include(property, value))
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

        /// <summary>
        /// Names a count of each of the three resources. Every message that lists them comes through
        /// here, so renaming a resource in <see cref="GetFrontierResourceInfo"/> renames it
        /// everywhere rather than leaving stale copies behind.
        /// </summary>
        public static string FormatResourceCounts(int albion, int midgard, int hibernia, int veilDust = 0, bool useAnd = false)
        {
            string albionName = GetFrontierResourceInfo(EFrontierResource.AvalonHerbs).name;
            string midgardName = GetFrontierResourceInfo(EFrontierResource.RunicOre).name;
            string hiberniaName = GetFrontierResourceInfo(EFrontierResource.CelticLumber).name;
            string last = useAnd ? "and " : string.Empty;

            if (veilDust <= 0)
                return $"{albion} {albionName}, {midgard} {midgardName}, {last}{hibernia} {hiberniaName}";

            return $"{albion} {albionName}, {midgard} {midgardName}, {hibernia} {hiberniaName}, {last}{veilDust} {VeilDustName}";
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

        internal static void NotifyOwnerExcept(DbKeepReforgeOrder order, string message, string exceptPlayerId, eChatType chatType = eChatType.CT_Important)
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

        public static double GetItemUtility(DbInventoryItem item)
        {
            if (item == null)
                return 0;

            if (item.Utility > 0)
                return item.Utility;

            return new GameInventoryItem(item).GetTotalUtility();
        }

        public static double GetReforgeUtilityBudget(DbInventoryItem item)
        {
            if (item == null)
                return 0;

            return GetReforgeUtilityBudget(storedUtility: GetItemUtility(item), currentStats: GetCurrentStatLines(item));
        }

        /// <summary>The larger of an item's stored utility and what its reforgeable lines are worth.</summary>
        public static double GetReforgeUtilityBudget(double storedUtility, IEnumerable<KeepReforgeStatLine> currentStats)
        {
            double currentStatUtility = 0;
            foreach (KeepReforgeStatLine line in currentStats)
            {
                currentStatUtility += GetUtility(line.property, line.value);
            }

            return Math.Max(storedUtility, currentStatUtility);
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

            lock (_resourceStorageLock)
            {
                if (_resourceStorages.TryGetValue(id, out DbFrontierResourceStorage storage))
                    return storage;

                storage = GameServer.Database.FindObjectByKey<DbFrontierResourceStorage>(id);
                if (storage == null)
                {
                    storage = new DbFrontierResourceStorage
                    {
                        StorageId = id,
                        StorageType = storageType,
                        StorageKey = storageKey,
                        LastUpdated = DateTime.UtcNow,
                    };

                    if (!GameServer.Database.AddObject(storage))
                        return storage;
                }

                _resourceStorages[id] = storage;
                return storage;
            }
        }

        private static int DepositCarriedResourcesIntoOrder(BTPlayer player, DbKeepReforgeOrder order, out int albion, out int midgard, out int hibernia, out int veilDust)
        {
            albion = 0;
            midgard = 0;
            hibernia = 0;
            veilDust = 0;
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
                switch (GetFrontierResourceKind(item))
                {
                    case EFrontierResource.AvalonHerbs:
                        take = Math.Min(count, Math.Max(0, order.AlbionResourcesRequired - order.AlbionResourcesStored));
                        order.AlbionResourcesStored += take;
                        albion += take;
                        break;
                    case EFrontierResource.RunicOre:
                        take = Math.Min(count, Math.Max(0, order.MidgardResourcesRequired - order.MidgardResourcesStored));
                        order.MidgardResourcesStored += take;
                        midgard += take;
                        break;
                    case EFrontierResource.CelticLumber:
                        take = Math.Min(count, Math.Max(0, order.HiberniaResourcesRequired - order.HiberniaResourcesStored));
                        order.HiberniaResourcesStored += take;
                        hibernia += take;
                        break;
                    case EFrontierResource.VeilDust:
                        take = Math.Min(count, Math.Max(0, order.VeilDustResourcesRequired - order.VeilDustResourcesStored));
                        order.VeilDustResourcesStored += take;
                        veilDust += take;
                        break;
                }

                if (take <= 0)
                    continue;

                if (take >= count)
                    player.Inventory.RemoveItem(item);
                else
                    player.Inventory.RemoveCountFromStack(item, take);
            }

            int total = albion + midgard + hibernia + veilDust;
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

            (EFrontierResource kind, int count)[] refunds =
            [
                (EFrontierResource.AvalonHerbs, Math.Max(0, order.AlbionResourcesStored)),
                (EFrontierResource.RunicOre, Math.Max(0, order.MidgardResourcesStored)),
                (EFrontierResource.CelticLumber, Math.Max(0, order.HiberniaResourcesStored)),
                (EFrontierResource.VeilDust, Math.Max(0, order.VeilDustResourcesStored)),
            ];

            int emptySlots = player.Inventory.CountSlots(false, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            int newStacksNeeded = 1; // Stored item returned by cancellation.

            foreach ((EFrontierResource kind, int count) in refunds)
            {
                if (count <= 0)
                    continue;

                FrontierResourceInfo info = GetFrontierResourceInfo(kind);
                DbItemTemplate template = EnsureFrontierResourceTemplate(kind);
                if (template == null)
                {
                    error = $"Could not find {info.name} for refund";
                    return false;
                }

                int carried = GetCarriedFrontierResourceCount(player, kind);
                if (IsCarryCapped(kind) && carried + count > GetFrontierResourceCarryCap(player))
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

            if (!RefundFrontierResource(player, EFrontierResource.AvalonHerbs, order.AlbionResourcesStored)
                || !RefundFrontierResource(player, EFrontierResource.RunicOre, order.MidgardResourcesStored)
                || !RefundFrontierResource(player, EFrontierResource.CelticLumber, order.HiberniaResourcesStored)
                || !RefundFrontierResource(player, EFrontierResource.VeilDust, order.VeilDustResourcesStored))
            {
                return false;
            }

            order.AlbionResourcesStored = 0;
            order.MidgardResourcesStored = 0;
            order.HiberniaResourcesStored = 0;
            order.VeilDustResourcesStored = 0;
            return true;
        }

        private static bool RefundFrontierResource(BTPlayer player, EFrontierResource kind, int count)
        {
            count = Math.Max(0, count);
            if (count <= 0)
                return true;

            DbItemTemplate template = EnsureFrontierResourceTemplate(kind);
            if (template == null)
                return false;

            GameInventoryItem item = GameInventoryItem.Create(template);
            item.Count = count;
            item.Creator = GatherResourceCreator;
            return player.Inventory.AddTemplate(item, count, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
        }

        internal static bool ValidateTimerResourceSelection(DbKeepReforgeOrder order, FrontierResourceCounts requested, string timerVersion, FrontierResourceCounts carried, out string error)
        {
            error = null;
            if (requested == null || requested.albion < 0 || requested.midgard < 0 || requested.hibernia < 0 || requested.veilDust != 0)
            {
                error = "Choose how many Avalon Herbs, Runic Ore and Celtic Lumber to add.";
                return false;
            }

            long total = (long)requested.albion + requested.midgard + requested.hibernia;
            if (total <= 0)
            {
                error = "Choose at least one frontier resource.";
                return false;
            }

            if (order == null || order.Status != (int)KeepReforgeOrderStatus.InProgress
                || timerVersion != order.CompletesAt.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture))
            {
                error = "The reforge timer has changed. Refresh the forge and choose your resources again.";
                return false;
            }

            if (total > GetResourcesNeededToFinish(order))
            {
                error = "Those resources exceed the remaining reforge time. Refresh and choose fewer resources.";
                return false;
            }

            if (carried == null || requested.albion > carried.albion || requested.midgard > carried.midgard || requested.hibernia > carried.hibernia)
            {
                error = "You are not carrying all of the selected resources. Refresh and choose your resources again.";
                return false;
            }

            return true;
        }

        internal static int TakeCarriedResourcesForTimer(GamePlayer player, FrontierResourceCounts requested, out int albion, out int midgard, out int hibernia)
        {
            albion = 0;
            midgard = 0;
            hibernia = 0;
            if (player?.Inventory == null || requested == null)
                return 0;

            List<DbInventoryItem> resources = new();
            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (IsFrontierResource(item))
                {
                    resources.Add(item);
                }
            }

            FrontierResourceCounts remaining = new() { albion = requested.albion, midgard = requested.midgard, hibernia = requested.hibernia };
            foreach (DbInventoryItem item in resources)
            {
                EFrontierResource kind = GetFrontierResourceKind(item);
                int count = Math.Max(1, item.Count);
                int take = Math.Min(count, remaining.Get(kind));
                if (take <= 0)
                    continue;

                bool removed = take >= count
                    ? player.Inventory.RemoveItem(item)
                    : player.Inventory.RemoveCountFromStack(item, take);
                if (!removed)
                    continue;

                remaining.Add(kind, -take);
                switch (GetFrontierResourceRealm(item))
                {
                    case eRealm.Albion:
                        albion += take;
                        break;
                    case eRealm.Midgard:
                        midgard += take;
                        break;
                    case eRealm.Hibernia:
                        hibernia += take;
                        break;
                    default:
                        continue;
                }

            }

            return albion + midgard + hibernia;
        }

        private static int GetResourcesNeededToFinish(DbKeepReforgeOrder order)
        {
            if (order == null || order.Status != (int)KeepReforgeOrderStatus.InProgress)
                return 0;

            double remainingSeconds = (order.CompletesAt - DateTime.UtcNow).TotalSeconds;
            if (remainingSeconds <= 0)
                return 0;

            return (int)Math.Ceiling(remainingSeconds / ResourceTimeReductionSeconds);
        }

        private static bool OrderHasInitialResources(DbKeepReforgeOrder order)
        {
            return order != null
                && order.AlbionResourcesStored >= order.AlbionResourcesRequired
                && order.MidgardResourcesStored >= order.MidgardResourcesRequired
                && order.HiberniaResourcesStored >= order.HiberniaResourcesRequired
                && order.VeilDustResourcesStored >= order.VeilDustResourcesRequired;
        }

        /// <summary>Pays realm standing for putting resources into an order another account owns.</summary>
        private static void AwardReforgeContributionStanding(BTPlayer player, DbKeepReforgeOrder order)
        {
            if (player == null || order == null || string.IsNullOrEmpty(order.OwnerAccountName))
                return;

            if (string.Equals(order.OwnerAccountName, player.AccountName, StringComparison.OrdinalIgnoreCase))
                return;

            RealmStandingService.AwardSource(player, EStandingSource.ReforgeContribution);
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
            if (player == null || resourceCount < ResourceRewardBatchSize)
                return;

            int completions = resourceCount / ResourceRewardBatchSize;
            FrontierResourceTaskState task = GetResourceTask(player);
            bool targetedCompletion = task != null
                && string.Equals(task.taskType, taskType, StringComparison.OrdinalIgnoreCase)
                && task.locationId == locationId;

            // Each delivered frontier resource is worth three yellow-con mob kills.
            long xp = GameServer.ServerRules.GetExperienceForLiving(player.Level) * resourceCount * 3;
            long currentLevelExp = player.ExperienceForNextLevel - player.ExperienceForCurrentLevel;
            xp = LevelExperienceRewardCalculator.Apply(xp, currentLevelExp, player.Settings.KeepReforgeExpThisLevel, out bool capReached);
            if (xp > 0)
                player.GainExperience(eXPSource.KeepReforge, xp, false);
            if (capReached)
                player.Out.SendMessage("You have reached the maximum amount of experience you can gain from keep reforging for this level!", eChatType.CT_Important, eChatLoc.CL_ChatWindow);

            for (int i = 0; i < completions; i++)
            {
                player.FrontierParticipant?.AddEffort(50);
                player.GainBountyPoints(ResourceRewardBatchSize * ResourceBountyRewardPerResource, false, false, true);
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

        private static DbCharacterXTaskProgress GetResourceTaskProgress(GamePlayer player, bool create, string key = ResourceTaskProgressKey)
        {
            if (player == null)
                return null;

            DbCharacterXTaskProgress progress = null;
            foreach (DbCharacterXTaskProgress item in GameServer.Database.SelectObjects<DbCharacterXTaskProgress>(DB.Column(nameof(DbCharacterXTaskProgress.Character_ID)).IsEqualTo(player.InternalID)))
            {
                if (string.Equals(item.Task, key, StringComparison.Ordinal))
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
                Task = key,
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

        private static bool StoreItemForOrder(DbInventoryItem item)
        {
            // Items handed to the player during this session (reforge claims, fresh loot, crafted goods) only get
            // their row inserted when the inventory is next saved, so an UPDATE here would silently match no rows.
            bool stored = item.IsPersisted
                ? GameServer.Database.SaveObject(item)
                : GameServer.Database.AddObject(item);

            return stored && item.IsPersisted;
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

            bool guild = keep?.Guild != null
                && !string.IsNullOrWhiteSpace(order.OwnerGuildId)
                && string.Equals(order.OwnerGuildId, keep.Guild.GuildID, StringComparison.Ordinal);
            bool alliance = !guild
                && keep?.Guild?.alliance != null
                && !string.IsNullOrWhiteSpace(order.OwnerAllianceName)
                && string.Equals(order.OwnerAllianceName, keep.Guild.alliance.DbAlliance?.AllianceName, StringComparison.Ordinal);

            if (guild)
                return 500;
            if (alliance)
                return 300;
            return 100;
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

            FrontierResourceStore.ClearKeep(keep);
            SupplyStore.ClearKeep(keep);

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

            /*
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
            */
        }

        /*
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
        */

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
                player.Out.SendMessage("The initiation craft was interrupted. The reforge is ready for another attempt.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
            int durationHours = GetReforgeDurationHours(keep: keep, crafter: player);
            order.CompletesAt = DateTime.UtcNow.AddHours(durationHours);
            GameServer.Database.SaveObject(order);

            eCraftingSkill requiredSkill = (eCraftingSkill)order.RequiredCraftSkill;
            player.GainCraftingSkill(requiredSkill, CrafterSkillReward);
            if (!string.Equals(order.OwnerPlayerId, player.ObjectId, StringComparison.Ordinal))
            {
                player.GainBountyPoints(CrafterBountyReward, false, false, true);
                player.Out.SendMessage($"You earn {CrafterBountyReward} bounty points for successfully starting {order.OwnerName}'s keep reforge.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                AwardReforgeContributionStanding(player, order);
            }

            player.Out.SendMessage($"{order.ItemName} is now reforging in {order.KeepName}. It will complete in {durationHours} hours. Each additional frontier resource delivered to this order cuts 15 minutes from the timer.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            NotifyOwnerExcept(order, $"{order.ItemName} is now reforging in {order.KeepName}. Each additional frontier resource cuts 15 minutes from the timer.", player.ObjectId);
            NotifyKeepRealm(keep, (eRealm)order.Realm, $"{order.KeepName} has begun reforging {order.OwnerName}'s {order.ItemName}. Deliver frontier resources to shorten the timer.", eChatType.CT_System);
            return 0;
        }

        internal static bool CanUseOrderAtCurrentKeep(BTPlayer player, DbKeepReforgeOrder order, bool requireExposed, out string error)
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

            if (requireExposed && !ExposedKeepService.Instance.IsExposed(keep, player.Realm))
            {
                error = NotExposedError;
                return false;
            }

            return true;
        }

        internal static DbKeepReforgeOrder GetOrder(string orderId)
        {
            if (string.IsNullOrWhiteSpace(orderId))
                return null;

            return GameServer.Database.FindObjectByKey<DbKeepReforgeOrder>(orderId);
        }

        internal static DbInventoryItem GetStoredItem(DbKeepReforgeOrder order)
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

        private static object SnapshotResourceCounts(int albion, int midgard, int hibernia, int veilDust = 0)
        {
            return new
            {
                albion,
                midgard,
                hibernia,
                veilDust,
                total = albion + midgard + hibernia + veilDust,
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
            bool reforgeProcUpgradeAlreadyApplied = HasReforgeProcUpgradeApplied(sourceItem);
            DbItemUnique unique = new(sourceItem.Template);
            unique.Name = GetReforgedItemName(sourceItem.Name);
            GameInventoryItem reforgedItem = GameInventoryItem.Create(unique);
            reforgedItem.Count = Math.Max(1, sourceItem.Count);
            reforgedItem.IsCrafted = sourceItem.IsCrafted;
            reforgedItem.Color = sourceItem.Color;
            reforgedItem.Emblem = sourceItem.Emblem;
            reforgedItem.Extension = sourceItem.Extension;
            reforgedItem.SalvageExtension = sourceItem.SalvageExtension;
            reforgedItem.Condition = sourceItem.Condition;
            reforgedItem.Durability = sourceItem.Durability;
            CopyReforgeEffectState(sourceItem, reforgedItem);
            BlackthornPatternItemCopyHelper.CopyProgressionData(sourceItem, reforgedItem);
            reforgedItem.Experience = sourceItem.Experience;
            reforgedItem.IsTradable = false;
            PrependReforgeDescription(reforgedItem, order);
            reforgedItem.CopyBreadcrumbsFrom(sourceItem.GetBreadcrumbs());
            reforgedItem.AddBreadcrumb(KeepReforgeBreadcrumb);

            List<KeepReforgeStatLine> lines = new(stats);
            lines.AddRange(GetKeptLines(item: sourceItem));
            ApplyStats(reforgedItem, lines);
            ApplyReforgeProcUpgrade(reforgedItem, reforgeProcUpgradeAlreadyApplied);
            KeepReforgeAppearanceService.ApplyToReforgedItem(order, sourceItem, reforgedItem);
            reforgedItem.Creator = BuildCrafterSignature(order);
            return reforgedItem;
        }

        public static string GetReforgedItemName(string name)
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

            string line = $"{KeepReforgeDescriptionPrefix}{order.KeepName}.";
            if (string.IsNullOrWhiteSpace(item.Description))
            {
                item.Description = line;
                return;
            }

            if (item.Description?.Contains(line, StringComparison.OrdinalIgnoreCase) == true)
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

            // A freshly built item has no row yet; it is inserted when it reaches the player's inventory or an order.
            if (item.IsPersisted)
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

            if (order.CompletesAt > DateTime.UtcNow)
                return;

            // A deposit may have changed this row since the caller read it; complete the
            // current row under the order lock instead of saving the caller's stale copy.
            bool completed = false;
            lock (GetOrderLock(order.OrderId))
            {
                DbKeepReforgeOrder current = GetOrder(order.OrderId) ?? order;
                DateTime now = DateTime.UtcNow;
                if (current.Status == (int)KeepReforgeOrderStatus.InProgress && current.CompletesAt <= now)
                {
                    current.Status = (int)KeepReforgeOrderStatus.Complete;
                    current.CompletesAt = now;
                    GameServer.Database.SaveObject(current);
                    completed = true;
                }

                order.Status = current.Status;
                order.CompletesAt = current.CompletesAt;
            }

            if (completed)
                NotifyOwner(order, $"{order.ItemName} has finished reforging at {order.KeepName}. Return to the keep while your realm holds it to claim the item.");
        }

        public static bool HasReforgeProcUpgradeApplied(DbInventoryItem item)
        {
            return IsKeepReforged(item: item);
        }

        /// <summary>Whether a keep forge has reforged this item.</summary>
        public static bool IsKeepReforged(DbInventoryItem item)
        {
            return item != null && (IsKeepReforged(template: item.Template) || HasKeepReforgeMarks(item: item));
        }

        /// <summary>
        /// The keep forge marks that live on the item rather than its template: the crafter signature and the
        /// breadcrumb. Callers that already know the template's answer check only these.
        /// </summary>
        public static bool HasKeepReforgeMarks(DbInventoryItem item)
        {
            if (!string.IsNullOrWhiteSpace(item.Creator)
                && item.Creator.StartsWith(KeepReforgeCreatorPrefix, StringComparison.OrdinalIgnoreCase))
                return true;

            return item.HasBreadcrumb(message: KeepReforgeBreadcrumb);
        }

        /// <summary>Whether a keep forge made this unique template. Only the description marker lives on the template.</summary>
        public static bool IsKeepReforged(DbItemTemplate template)
        {
            return template?.Description?.Contains(KeepReforgeDescriptionPrefix, StringComparison.OrdinalIgnoreCase) == true;
        }

        private static void ApplyReforgeProcUpgrade(DbInventoryItem item, bool alreadyApplied)
        {
            if (item == null || alreadyApplied)
                return;

            ApplyReforgeAmplificationValue(item);

            if (item.MaxCharges > 0 || item.Charges > 0 || item.MaxCharges1 > 0 || item.Charges1 > 0)
            {
                item.MaxCharges = GetUpgradedReforgeMaxCharges(item.MaxCharges);
                item.MaxCharges1 = GetUpgradedReforgeMaxCharges(item.MaxCharges1);
            }

            if (item.ProcSpellID > 0 || item.ProcSpellID1 > 0)
            {
                item.ProcChance = GetUpgradedReforgeProcChance(item.ProcChance);
            }

            item.Dirty = true;
        }

        private static void ApplyReforgeAmplificationValue(DbInventoryItem item)
        {
            if (TryGetCookedSpellId(item, BlackthornPatternHelper.AmplificationEffectSlot.Proc, item.ProcSpellID, out int procSpellId))
                item.ProcSpellID = procSpellId;
            if (TryGetCookedSpellId(item, BlackthornPatternHelper.AmplificationEffectSlot.Proc1, item.ProcSpellID1, out int procSpellId1))
                item.ProcSpellID1 = procSpellId1;
            if ((item.MaxCharges > 0 || item.Charges > 0) && TryGetCookedSpellId(item, BlackthornPatternHelper.AmplificationEffectSlot.Charge, item.SpellID, out int spellId))
                item.SpellID = spellId;
            if ((item.MaxCharges1 > 0 || item.Charges1 > 0) && TryGetCookedSpellId(item, BlackthornPatternHelper.AmplificationEffectSlot.Charge1, item.SpellID1, out int spellId1))
                item.SpellID1 = spellId1;
        }

        private static bool TryGetCookedSpellId(DbInventoryItem item, BlackthornPatternHelper.AmplificationEffectSlot slot, int spellId, out int cookedSpellId)
        {
            cookedSpellId = 0;
            if (spellId <= 0)
                return false;

            Spell spell = SkillBase.GetSpellByID(spellId);
            if (!BlackthornPatternHelper.TryGetCookingAmplificationValue(item, slot, spell, out double cookedValue, out double addedValue))
                return false;

            Spell cookedSpell = BlackthornPatternHelper.GetSpellWithAmplifiedValue(spell, cookedValue);
            if (cookedSpell == null)
                return false;

            cookedSpellId = cookedSpell.ID;
            BlackthornPatternHelper.MarkAmplificationContribution(item, slot, spell, BlackthornPatternHelper.AmplificationMechanic.KeepReforge, addedValue);
            return true;
        }
    }
}
