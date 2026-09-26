using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.GS.Services;
using DOL.GS.Scripts;
using OpenDAoC.Pathing;

namespace DOL.GS
{
    public enum ResourceGatheringKind
    {
        Ore = 0,
        Wood = 1,
        Leather = 2,
        Herb = 3
    }

    public class ResourceGatheringNode : GameStaticItem
    {
        private const int DefaultGatherSeconds = 5;
        private const int DefaultRespawnMinSeconds = 300;
        private const int DefaultRespawnMaxSeconds = 1800;
        private const int GatherMoveTolerance = 120;
        private const string GatherTimerProperty = "BLACKTHORN_RESOURCE_GATHER_TIMER";
        private const float GroundSnapSearchUp = 4096f;
        private const float GroundSnapSearchDown = 8192f;
        private const float GroundSnapClosestRange = 8192f;
        private readonly object _gatherLock = new();
        private bool _isBeingGathered;

        public ResourceGatheringKind ResourceKind { get; set; } = ResourceGatheringKind.Ore;
        public int ResourceTier { get; set; }
        public int YieldCountMin { get; set; } = 2;
        public int YieldCountMax { get; set; } = 3;
        public int GatherSeconds { get; set; } = DefaultGatherSeconds;
        public int RespawnMinSeconds { get; set; } = DefaultRespawnMinSeconds;
        public int RespawnMaxSeconds { get; set; } = DefaultRespawnMaxSeconds;
        public int BoundKeepId { get; set; }
        public string BoundKeepName { get; set; }
        public bool IsKeepReforgeSupplyNode { get; set; }
        public eRealm FrontierResourceRealm { get; set; } = eRealm.None;

        public ResourceGatheringNode()
        {
            Realm = eRealm.None;
            LoadedFromScript = false;
            SetAppearance();
        }

        public void Configure(ResourceGatheringKind kind, int tier, int yieldMin = 2, int yieldMax = 3, int respawnMinSeconds = DefaultRespawnMinSeconds, int respawnMaxSeconds = DefaultRespawnMaxSeconds)
        {
            ResourceKind = kind;
            ResourceTier = Math.Clamp(tier, 0, 9);
            YieldCountMin = Math.Max(1, yieldMin);
            YieldCountMax = Math.Max(YieldCountMin, yieldMax);
            RespawnMinSeconds = Math.Max(1, respawnMinSeconds);
            RespawnMaxSeconds = Math.Max(RespawnMinSeconds, respawnMaxSeconds);
            SetAppearance();
        }

        public void BindToKeep(int keepId, string keepName)
        {
            BoundKeepId = Math.Max(0, keepId);
            BoundKeepName = keepName;
            IsKeepReforgeSupplyNode = BoundKeepId > 0;
            SetAppearance();
        }

        public void MarkAsKeepReforgeSupplyNode()
        {
            IsKeepReforgeSupplyNode = true;
            YieldCountMin = 2;
            YieldCountMax = 3;
            SetAppearance();
        }

        public void MarkAsKeepReforgeSupplyNode(eRealm resourceRealm)
        {
            IsKeepReforgeSupplyNode = true;
            FrontierResourceRealm = NormalizeFrontierResourceRealm(resourceRealm);
            YieldCountMin = 2;
            YieldCountMax = 3;
            SetAppearance();
        }

        public override bool AddToWorld()
        {
            if (ObjectState == eObjectState.Active)
                return false;

            lock (_gatherLock)
                _isBeingGathered = false;

            SnapToGround();
            SetAppearance();

            bool added = base.AddToWorld();
            if (added)
                SaveIntoDatabase();

            return added;
        }

        public bool SnapToGround(int? hintZ = null)
        {
            Zone zone = WorldMgr.GetRegion(CurrentRegionID)?.GetZone(X, Y);
            if (zone == null || !zone.IsPathfindingEnabled)
                return false;

            int searchZ = hintZ ?? Z;
            EDtPolyFlags[] filters = PathfindingProvider.Instance.DefaultFilters;
            Vector3 referencePosition = new(X, Y, searchZ);

            // Prefer the navmesh point closest to the intended height. Starting a floor
            // query several thousand units above the node can select an upper level in
            // multi-level terrain, leaving the resource visibly nearby but outside the
            // normal 3D interaction radius.
            Vector3? fixedPos = PathfindingProvider.Instance.GetClosestPoint(
                zone,
                referencePosition,
                32f,
                32f,
                GroundSnapClosestRange,
                filters);

            Vector3 searchFrom = new(X, Y, searchZ + GroundSnapSearchUp);
            fixedPos ??= PathfindingProvider.Instance.GetFloorBeneath(zone, searchFrom, GroundSnapSearchDown, filters);

            fixedPos ??= PathfindingProvider.Instance.GetRoofAbove(zone, referencePosition, GroundSnapSearchUp, filters);

            if (!fixedPos.HasValue)
                return false;

            X = (int)Math.Round(fixedPos.Value.X);
            Y = (int)Math.Round(fixedPos.Value.Y);
            Z = (int)Math.Round(fixedPos.Value.Z);
            return true;
        }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            if (ObjectState != eObjectState.Active)
                return true;

            if (!Properties.ENABLE_KEEP_REFORGE)
            {
                player.Out.SendMessage("Resource gathering is not enabled.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return true;
            }

            if (player.IsStealthed)
            {
                player.Out.SendMessage("You cannot gather while stealthed.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return true;
            }

            if (player.InCombat)
            {
                player.Out.SendMessage("You cannot gather while in combat.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return true;
            }

            lock (_gatherLock)
            {
                if (_isBeingGathered)
                {
                    player.Out.SendMessage($"{GetName(0, true)} is already being gathered.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return true;
                }

                _isBeingGathered = true;
            }

            CancelActiveGather(player);

            int gatherSeconds = player.effectListComponent.ContainsEffectForEffectType(eEffect.SupplyLines) ? 1 : GatherSeconds;

            player.Out.SendMessage($"You begin gathering from {GetName(0, false)}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendTimerWindow($"Gathering {Name}", gatherSeconds);
            player.Emote(eEmote.PlayerPickup);

            ECSGameTimer timer = new(player, GatherTimerCallback, gatherSeconds * 1000);
            timer.Properties.SetProperty("node", this);
            timer.Properties.SetProperty("startX", player.X);
            timer.Properties.SetProperty("startY", player.Y);
            timer.Properties.SetProperty("startZ", player.Z);
            player.TempProperties.SetProperty(GatherTimerProperty, timer);
            return true;
        }

        private int GatherTimerCallback(ECSGameTimer timer)
        {
            GamePlayer player = timer.Owner as GamePlayer;
            ResourceGatheringNode node = timer.Properties.GetProperty<ResourceGatheringNode>("node");

            if (player == null || node == null)
                return 0;

            player.TempProperties.RemoveProperty(GatherTimerProperty);
            player.Out.SendCloseTimerWindow();

            try
            {
                if (node.ObjectState != eObjectState.Active)
                    return 0;

                if (player.IsStealthed)
                {
                    player.Out.SendMessage("You entered stealth and interrupted your gathering.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return 0;
                }

                if (player.InCombat)
                {
                    player.Out.SendMessage("Combat interrupts your gathering.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return 0;
                }

                int startX = timer.Properties.GetProperty<int>("startX");
                int startY = timer.Properties.GetProperty<int>("startY");
                int startZ = timer.Properties.GetProperty<int>("startZ");
                if (new Point3D(startX, startY, startZ).GetDistanceTo(player) > GatherMoveTolerance)
                {
                    player.Out.SendMessage("Moving interrupts your gathering.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return 0;
                }

                if (!node.IsWithinRadius(player, node.InteractDistance))
                {
                    player.Out.SendMessage("You moved too far away to finish gathering.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return 0;
                }

                if (!node.TryGiveResource(player))
                    return 0;

                if (node.IsKeepReforgeSupplyNode)
                {
                    node.Delete();
                    node.DeleteFromDatabase();
                }
                else if (node.RemoveFromWorld())
                {
                    int respawnSeconds = Util.Random(node.RespawnMinSeconds, node.RespawnMaxSeconds);
                    node.StartRespawn(respawnSeconds);
                }
            }
            finally
            {
                lock (node._gatherLock)
                    node._isBeingGathered = false;
            }

            return 0;
        }

        private static void CancelActiveGather(GamePlayer player)
        {
            ECSGameTimer oldTimer = player.TempProperties.GetProperty<ECSGameTimer>(GatherTimerProperty);
            if (oldTimer == null)
                return;

            ResourceGatheringNode oldNode = oldTimer.Properties.GetProperty<ResourceGatheringNode>("node");
            oldTimer.Stop();
            player.TempProperties.RemoveProperty(GatherTimerProperty);
            player.Out.SendCloseTimerWindow();

            if (oldNode != null)
            {
                lock (oldNode._gatherLock)
                    oldNode._isBeingGathered = false;
            }
        }

        private bool TryGiveResource(GamePlayer player)
        {
            if (IsKeepReforgeSupplyNode)
            {
                FrontierResourceInfo info = GetResolvedFrontierResourceInfo();
                int resourceCount = RollResourceYield();
                if (!KeepReforgeService.TryGiveFrontierResource(player, info.realm, resourceCount, out int given))
                    return false;

                string supplyLocalText = BoundKeepId > 0 && !string.IsNullOrWhiteSpace(BoundKeepName)
                    ? $" from the lands around {BoundKeepName}"
                    : string.Empty;
                AuditLogService.Record(player, AuditLogService.KeepReforgeResourcesGathered, new
                {
                    player = AuditLogService.SnapshotPlayer(player),
                    resource = new
                    {
                        realm = info.realm.ToString(),
                        templateId = info.templateId,
                        name = info.name,
                        count = given,
                    },
                    node = new
                    {
                        name = Name,
                        objectId = ObjectID,
                        regionId = CurrentRegionID,
                        x = X,
                        y = Y,
                        z = Z,
                    },
                    boundKeep = BoundKeepId > 0
                        ? new
                        {
                            id = BoundKeepId,
                            name = BoundKeepName,
                        }
                        : null,
                });
                player.Out.SendMessage($"You gather {given} {info.name}{supplyLocalText}.", eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                player.TempProperties.SetProperty(GamePlayer.RESOURCE_GATHER_TICK, player.CurrentRegion.Time);
                return true;
            }

            DbItemTemplate template = GetRewardTemplate(player.Realm);
            if (template == null)
            {
                player.Out.SendMessage("This resource has no usable material template yet.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            GameInventoryItem item = GameInventoryItem.Create(template);
            item.Count = RollResourceYield();
            if (!player.ReceiveItem(null, item))
            {
                if (!KeepReforgeService.CanCarryFrontierResource(player, item))
                {
                    int carryCap = KeepReforgeService.GetFrontierResourceCarryCap(player);
                    player.Out.SendMessage($"You can only carry {carryCap} {template.Name} at a time.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    player.Out.SendMessage("Your backpack is full.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }

                return false;
            }

            string localText = BoundKeepId > 0 && !string.IsNullOrWhiteSpace(BoundKeepName)
                ? $" from the lands around {BoundKeepName}"
                : string.Empty;
            player.Out.SendMessage($"You gather {item.Count} {template.Name}{localText}.", eChatType.CT_Items, eChatLoc.CL_SystemWindow);
            player.TempProperties.SetProperty(GamePlayer.RESOURCE_GATHER_TICK, player.CurrentRegion.Time);
            AwardGatheringSkill(player);
            return true;
        }

        private static int RollResourceYield()
        {
            return Util.Chance(50) ? 2 : 3;
        }

        private DbItemTemplate GetRewardTemplate(eRealm playerRealm)
        {
            if (ResourceKind == ResourceGatheringKind.Herb && BoundKeepId <= 0)
            {
                DbItemTemplate herbs = StartDbCache.GetItemTemplate("dbe_926292");
                if (herbs != null)
                    return herbs;
            }

            eRealm realm = playerRealm is eRealm.Albion or eRealm.Midgard or eRealm.Hibernia ? playerRealm : eRealm.Albion;
            SalvageMaterialType materialType = ResourceKind switch
            {
                ResourceGatheringKind.Wood => SalvageMaterialType.Wood,
                ResourceGatheringKind.Leather => SalvageMaterialType.Leather,
                ResourceGatheringKind.Herb => SalvageMaterialType.Cloth,
                _ => SalvageMaterialType.Metal
            };

            string id = EnhancementManager.SALVAGE_MATERIALS
                .Where(material => material.Realm == realm && material.Type == materialType && material.Tier == ResourceTier)
                .Select(material => material.Id_nb)
                .FirstOrDefault();

            return StartDbCache.GetItemTemplate(id);
        }

        private void AwardGatheringSkill(GamePlayer player)
        {
            eCraftingSkill skill = ResourceKind switch
            {
                ResourceGatheringKind.Wood => eCraftingSkill.WoodWorking,
                ResourceGatheringKind.Leather => eCraftingSkill.LeatherCrafting,
                ResourceGatheringKind.Herb => eCraftingSkill.HerbalCrafting,
                _ => eCraftingSkill.MetalWorking
            };

            int skillCap = Math.Min(1000, (ResourceTier + 1) * 100);
            if (player.GetCraftingSkillValue(skill) < skillCap && Util.Chance(25))
            {
                player.GainCraftingSkill(skill, 1);
                player.Out.SendUpdateCraftingSkills();
            }
        }

        public void SetAppearance()
        {
            if (IsKeepReforgeSupplyNode)
            {
                FrontierResourceInfo info = GetResolvedFrontierResourceInfo();
                Model = (ushort)info.model;
                Name = info.name;
                return;
            }

            switch (ResourceKind)
            {
                case ResourceGatheringKind.Wood:
                    Model = 573;
                    Name = $"{GetLocalNamePrefix()}{GetTierPrefix()} Timber";
                    break;
                case ResourceGatheringKind.Leather:
                    Model = 645;
                    Name = $"{GetLocalNamePrefix()}{GetTierPrefix()} Hide";
                    break;
                case ResourceGatheringKind.Herb:
                    Model = 1311;
                    Name = $"{GetLocalNamePrefix()}{GetTierPrefix()} Herbs";
                    break;
                default:
                    Model = 1305;
                    Name = $"{GetLocalNamePrefix()}{GetTierPrefix()} Ore Deposit";
                    break;
            }
        }

        private FrontierResourceInfo GetResolvedFrontierResourceInfo()
        {
            FrontierResourceInfo info = KeepReforgeService.GetFrontierResourceInfo(GetFrontierResourceRealm());
            FrontierResourceRealm = info.realm;
            return info;
        }

        private eRealm GetFrontierResourceRealm()
        {
            if (FrontierResourceRealm is eRealm.Albion or eRealm.Midgard or eRealm.Hibernia)
                return FrontierResourceRealm;

            eRealm regionRealm = BTUtils.GetRealmFromRegionId(CurrentRegionID);
            if (regionRealm is eRealm.Albion or eRealm.Midgard or eRealm.Hibernia)
                return regionRealm;

            return eRealm.Albion;
        }

        private static eRealm NormalizeFrontierResourceRealm(eRealm realm)
        {
            return realm is eRealm.Albion or eRealm.Midgard or eRealm.Hibernia
                ? realm
                : eRealm.None;
        }

        private string GetLocalNamePrefix()
        {
            return BoundKeepId > 0 && !string.IsNullOrWhiteSpace(BoundKeepName)
                ? $"{BoundKeepName} "
                : string.Empty;
        }

        private string GetTierPrefix()
        {
            string[] prefixes =
            [
                "Rough",
                "Common",
                "Worked",
                "Rich",
                "Fine",
                "Dense",
                "Pristine",
                "Rare",
                "Ancient",
                "Legendary"
            ];

            return prefixes[Math.Clamp(ResourceTier, 0, prefixes.Length - 1)];
        }

        public override void SaveIntoDatabase()
        {
            base.SaveIntoDatabase();

            if (InternalID == null)
                return;

            DbWorldObject dbObj = GameServer.Database.FindObjectByKey<DbWorldObject>(InternalID);
            if (dbObj == null)
                return;

            dbObj.LootTableName = SerializeResourceData();
            dbObj.ClassType = GetType().FullName;
            dbObj.RespawnInterval = 0;
            GameServer.Database.SaveObject(dbObj);
        }

        public override void LoadFromDatabase(DataObject obj)
        {
            base.LoadFromDatabase(obj);

            if (obj is DbWorldObject dbObj)
                LoadResourceData(dbObj.LootTableName);

            SetAppearance();
        }

        private string SerializeResourceData()
        {
            return string.Join("|", "resource", (int)ResourceKind, ResourceTier, YieldCountMin, YieldCountMax, GatherSeconds, RespawnMinSeconds, RespawnMaxSeconds, BoundKeepId, BoundKeepName ?? string.Empty, IsKeepReforgeSupplyNode ? 1 : 0, (int)GetFrontierResourceRealm());
        }

        private void LoadResourceData(string data)
        {
            if (string.IsNullOrWhiteSpace(data))
                return;

            string[] parts = data.Split('|');
            if (parts.Length < 8 || !string.Equals(parts[0], "resource", StringComparison.OrdinalIgnoreCase))
                return;

            if (int.TryParse(parts[1], out int kind))
                ResourceKind = Enum.IsDefined(typeof(ResourceGatheringKind), kind) ? (ResourceGatheringKind)kind : ResourceGatheringKind.Ore;

            if (int.TryParse(parts[2], out int tier))
                ResourceTier = Math.Clamp(tier, 0, 9);

            if (int.TryParse(parts[3], out int yieldMin))
                YieldCountMin = Math.Max(1, yieldMin);

            if (int.TryParse(parts[4], out int yieldMax))
                YieldCountMax = Math.Max(YieldCountMin, yieldMax);

            if (int.TryParse(parts[5], out int gatherSeconds))
                GatherSeconds = Math.Max(1, gatherSeconds);

            if (int.TryParse(parts[6], out int respawnMin))
                RespawnMinSeconds = Math.Max(1, respawnMin);

            if (int.TryParse(parts[7], out int respawnMax))
                RespawnMaxSeconds = Math.Max(RespawnMinSeconds, respawnMax);

            if (parts.Length > 8 && int.TryParse(parts[8], out int keepId))
                BoundKeepId = Math.Max(0, keepId);

            if (parts.Length > 9)
                BoundKeepName = parts[9];

            if (parts.Length > 10 && int.TryParse(parts[10], out int isSupplyNode))
                IsKeepReforgeSupplyNode = isSupplyNode > 0;
            else if (BoundKeepId > 0)
                IsKeepReforgeSupplyNode = true;

            if (parts.Length > 11 && int.TryParse(parts[11], out int resourceRealm))
                FrontierResourceRealm = NormalizeFrontierResourceRealm((eRealm)resourceRealm);

            if (IsKeepReforgeSupplyNode)
            {
                YieldCountMin = 2;
                YieldCountMax = 3;
            }
        }
    }
}
