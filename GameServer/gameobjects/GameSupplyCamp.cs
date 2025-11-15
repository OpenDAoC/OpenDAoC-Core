using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.Logging;

namespace DOL.GS
{
    public class GameSupplyCamp : GameStaticItem
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private DbSupplyCamp m_dbCamp;

        // Identity
        public int CampID { get; set; }
        public string CampName { get; set; }

        // Ownership
        public new eRealm Realm { get; set; }
        public eRealm OriginalRealm { get; set; }

        // Tier System
        public byte CurrentTier { get; set; }
        public int UpgradeProgress { get; set; }
        public Dictionary<string, int> UpgradeContributors { get; set; }

        // Supplies
        public int CurrentSupplies { get; set; }
        public int SupplyCapacity { get; set; }
        public int SupplyGenerationRate { get; set; }

        // Guards & Defenses (to be implemented in later phases)
        public List<GameSupplyCampGuard> Guards { get; set; }
        public List<GameObject> Barricades { get; set; }

        // Templates (loaded from database)
        public Dictionary<byte, DbSupplyCampGuardTemplate> GuardTemplates { get; set; }
        public Dictionary<byte, List<DbSupplyCampBarricade>> BarricadeTemplates { get; set; }

        // Capture
        public int CaptureRadius { get; set; }
        public DateTime LastCaptureTime { get; set; }
        public bool IsCaptureInProgress { get; set; }
        public GamePlayer CapturingPlayer { get; set; }

        public GameSupplyCamp()
        {
            UpgradeContributors = new Dictionary<string, int>();
            Guards = new List<GameSupplyCampGuard>();
            Barricades = new List<GameObject>();
            GuardTemplates = new Dictionary<byte, DbSupplyCampGuardTemplate>();
            BarricadeTemplates = new Dictionary<byte, List<DbSupplyCampBarricade>>();
            CurrentTier = 0;
            SupplyCapacity = Properties.SUPPLY_CAMP_CAPACITY;
            SupplyGenerationRate = Properties.SUPPLY_CAMP_SUPPLIES_PER_TICK;
            CaptureRadius = 500;
            Model = 3411; // Default supply crate model
        }

        // Loads all camps from database
        public static List<GameSupplyCamp> LoadAllFromDatabase()
        {
            var camps = new List<GameSupplyCamp>();
            var dbCamps = GameServer.Database.SelectAllObjects<DbSupplyCamp>();

            foreach (var dbCamp in dbCamps)
            {
                var camp = new GameSupplyCamp();
                camp.LoadFromDatabase(dbCamp);
                camps.Add(camp);
            }

            return camps;
        }

        // Loads camp data from database object
        public void LoadFromDatabase(DbSupplyCamp dbCamp)
        {
            m_dbCamp = dbCamp;

            CampID = dbCamp.CampID;
            CampName = dbCamp.Name;
            Name = dbCamp.Name;

            CurrentRegionID = dbCamp.Region;
            X = dbCamp.X;
            Y = dbCamp.Y;
            Z = dbCamp.Z;
            Heading = dbCamp.Heading;
            Model = dbCamp.Model;

            Realm = (eRealm)dbCamp.Realm;
            OriginalRealm = (eRealm)dbCamp.OriginalRealm;

            CurrentTier = dbCamp.CurrentTier;
            UpgradeProgress = dbCamp.UpgradeProgress;

            SupplyCapacity = dbCamp.SupplyCapacity;
            SupplyGenerationRate = dbCamp.SupplyGenerationRate;
            CurrentSupplies = dbCamp.CurrentSupplies;

            CaptureRadius = dbCamp.CaptureRadius;
            LastCaptureTime = dbCamp.LastCaptureTime;
        }

        // Saves camp data to database
        public void SaveToDatabase()
        {
            if (m_dbCamp == null)
            {
                m_dbCamp = new DbSupplyCamp();
                GameServer.Database.AddObject(m_dbCamp);
            }

            m_dbCamp.CampID = CampID;
            m_dbCamp.Name = CampName;

            m_dbCamp.Region = CurrentRegionID;
            m_dbCamp.X = X;
            m_dbCamp.Y = Y;
            m_dbCamp.Z = Z;
            m_dbCamp.Heading = Heading;
            m_dbCamp.Model = Model;

            m_dbCamp.Realm = (byte)Realm;
            m_dbCamp.OriginalRealm = (byte)OriginalRealm;

            m_dbCamp.CurrentTier = CurrentTier;
            m_dbCamp.UpgradeProgress = UpgradeProgress;

            m_dbCamp.SupplyCapacity = SupplyCapacity;
            m_dbCamp.SupplyGenerationRate = SupplyGenerationRate;
            m_dbCamp.CurrentSupplies = CurrentSupplies;

            m_dbCamp.CaptureRadius = CaptureRadius;
            m_dbCamp.LastCaptureTime = LastCaptureTime;

            GameServer.Database.SaveObject(m_dbCamp);
        }

        // Adds camp to world
        public override bool AddToWorld()
        {
            if (!base.AddToWorld())
                return false;

            LoadGuardTemplates();
            LoadExistingGuards();
            LoadExistingBarricades();

            return true;
        }

        // Removes camp from world
        public override bool RemoveFromWorld()
        {
            // Future: Cleanup guards and barricades (Phases 9-12)

            return base.RemoveFromWorld();
        }

        // Player interaction handler
        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            if (IsEnemyOf(player))
            {
                // Show capture info
                player.Out.SendMessage($"Supply Camp: {CampName}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage($"Realm: {Realm}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage($"Tier: {CurrentTier}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage($"Supplies: {CurrentSupplies}/{SupplyCapacity}", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                // Try to start capture
                if (CanCapture(player, out string reason))
                {
                    StartCapture(player);
                }
                else
                {
                    player.Out.SendMessage(reason, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
            else
            {
                // Show friendly info
                player.Out.SendMessage($"Supply Camp: {CampName}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage($"Realm: {Realm}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage($"Tier: {CurrentTier}/3", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage($"Guards: {Guards.Count} alive", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage($"Supplies: {CurrentSupplies}/{SupplyCapacity}", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                player.Out.SendMessage("", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                if (CurrentSupplies > 0)
                {
                    player.Out.SendMessage($"Use '/camp withdraw <amount>' to withdraw supplies", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }

                if (CanUpgrade())
                {
                    int nextTier = CurrentTier + 1;
                    int cost = GetUpgradeCost((byte)nextTier);
                    int remaining = cost - UpgradeProgress;
                    player.Out.SendMessage($"Upgrade Progress: {UpgradeProgress}/{cost} ({remaining} needed for Tier {nextTier})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    player.Out.SendMessage($"Use '/camp contribute <amount>' to contribute supplies", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    player.Out.SendMessage($"Camp is at maximum tier!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }

            return true;
        }

        // Checks if player is enemy of camp
        public bool IsEnemyOf(GamePlayer player)
        {
            return player.Realm != Realm;
        }

        // Checks if player is within capture radius
        public bool IsPlayerInCaptureRadius(GamePlayer player)
        {
            return this.IsWithinRadius(player, CaptureRadius);
        }

        // Gets capture time in milliseconds based on tier
        public int GetCaptureTime()
        {
            return CurrentTier switch
            {
                0 => Properties.SUPPLY_CAMP_CAPTURE_TIME_TIER0 * 1000,
                1 => Properties.SUPPLY_CAMP_CAPTURE_TIME_TIER1 * 1000,
                2 => Properties.SUPPLY_CAMP_CAPTURE_TIME_TIER2 * 1000,
                3 => Properties.SUPPLY_CAMP_CAPTURE_TIME_TIER3 * 1000,
                _ => Properties.SUPPLY_CAMP_CAPTURE_TIME_TIER0 * 1000
            };
        }

        // Gets upgrade cost for specified tier
        public int GetUpgradeCost(byte tier)
        {
            return tier switch
            {
                1 => Properties.SUPPLY_CAMP_UPGRADE_TIER1_COST,
                2 => Properties.SUPPLY_CAMP_UPGRADE_TIER2_COST,
                3 => Properties.SUPPLY_CAMP_UPGRADE_TIER3_COST,
                _ => 0
            };
        }

        // Generates supplies for camp (called by generation service)
        public void GenerateSupplies(int amount)
        {
            if (amount <= 0)
                return;

            CurrentSupplies = Math.Min(CurrentSupplies + amount, SupplyCapacity);
            SaveToDatabase();
        }

        // Player withdraws supplies from camp
        public bool WithdrawSupplies(GamePlayer player, int amount)
        {
            if (amount <= 0)
            {
                player.Out.SendMessage("Invalid amount.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (CurrentSupplies <= 0)
            {
                player.Out.SendMessage("This camp has no supplies available.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            int playerCapacity = SupplyCurrency.GetPlayerCapacity(player);
            int playerCurrent = SupplyCurrency.GetPlayerSupplies(player);
            int playerSpace = playerCapacity - playerCurrent;

            if (playerSpace <= 0)
            {
                player.Out.SendMessage("You are already at maximum supply capacity.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            int toTransfer = Math.Min(amount, Math.Min(CurrentSupplies, playerSpace));

            CurrentSupplies -= toTransfer;
            SupplyCurrency.AddSupplies(player, toTransfer);
            SaveToDatabase();

            player.Out.SendMessage($"You withdrew {toTransfer} supplies from {CampName}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"Camp supplies: {CurrentSupplies}/{SupplyCapacity}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"Your supplies: {playerCurrent + toTransfer}/{playerCapacity}", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            SupplyCampService.Instance.OnSupplyWithdrawn(this, player, toTransfer);

            return true;
        }

        // Checks if camp can be upgraded
        public bool CanUpgrade()
        {
            return CurrentTier < 3;
        }

        // Player contributes supplies toward next tier upgrade
        public void ContributeSupplies(GamePlayer player, int amount)
        {
            if (!CanUpgrade())
            {
                player.Out.SendMessage("This camp is already at maximum tier!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (amount <= 0)
            {
                player.Out.SendMessage("Invalid amount.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (!SupplyCurrency.HasEnoughSupplies(player, amount))
            {
                int playerSupplies = SupplyCurrency.GetPlayerSupplies(player);
                player.Out.SendMessage($"You don't have enough supplies! (You have: {playerSupplies})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Deduct from player
            if (!SupplyCurrency.RemoveSupplies(player, amount))
            {
                player.Out.SendMessage("Failed to remove supplies.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Add to progress
            UpgradeProgress += amount;

            // Track contributor
            string playerID = player.InternalID;
            if (UpgradeContributors.ContainsKey(playerID))
                UpgradeContributors[playerID] += amount;
            else
                UpgradeContributors[playerID] = amount;

            // Check if threshold met
            int nextTier = CurrentTier + 1;
            int cost = GetUpgradeCost((byte)nextTier);

            if (UpgradeProgress >= cost)
            {
                UpgradeToTier((byte)nextTier);
            }
            else
            {
                int remaining = cost - UpgradeProgress;
                player.Out.SendMessage($"You contributed {amount} supplies to {CampName}!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage($"Progress: {UpgradeProgress}/{cost} supplies ({remaining} remaining)", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                SupplyCampService.Instance.OnSupplyContributed(this, player, amount, UpgradeProgress, cost);

                // Broadcast contribution to nearby friendlies
                foreach (GamePlayer nearbyPlayer in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                {
                    if (nearbyPlayer.Realm == Realm && nearbyPlayer != player)
                    {
                        nearbyPlayer.Out.SendMessage($"{player.Name} contributed {amount} supplies to {CampName} ({UpgradeProgress}/{cost})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                }
            }

            SaveToDatabase();
        }

        // Upgrades camp to specified tier
        public void UpgradeToTier(byte newTier)
        {
            if (newTier <= CurrentTier || newTier > 3)
            {
                log.Error($"Invalid tier upgrade attempt: {CurrentTier} -> {newTier} at {CampName}");
                return;
            }

            byte oldTier = CurrentTier;
            CurrentTier = newTier;
            UpgradeProgress = 0;
            UpgradeContributors.Clear();

            // Spawn guard for this tier (tier 1 = guard index 0, tier 2 = guard index 1, tier 3 = guard index 2)
            byte guardIndex = (byte)(newTier - 1);
            SpawnGuard(guardIndex);

            // Spawn barricades for this tier
            SpawnBarricadesForTier(newTier);

            SaveToDatabase();

            // Broadcast upgrade
            string tierName = newTier switch
            {
                1 => "Light Fortification",
                2 => "Medium Fortification",
                3 => "Heavy Fortification",
                _ => $"Tier {newTier}"
            };

            foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (player.Realm == Realm)
                {
                    player.Out.SendMessage($"{CampName} has been upgraded to {tierName}!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                    player.Out.SendMessage($"{CampName} upgraded to Tier {newTier}!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
            }

            // Fire upgrade event
            SupplyCampService.Instance.OnCampUpgraded(this, oldTier, newTier);

            log.Info($"Supply camp {CampName} upgraded from Tier {oldTier} to Tier {newTier}");
        }

        // Resets camp to base tier, despawns all guards and barricades
        public void ResetUpgrades()
        {
            DespawnAllGuards();
            DespawnAllBarricades();

            CurrentTier = 0;
            UpgradeProgress = 0;
            UpgradeContributors.Clear();
        }

        // Despawns all guards
        public void DespawnAllGuards()
        {
            foreach (var guard in Guards.ToList())
            {
                guard.RemoveFromWorld();
            }
            Guards.Clear();
            DeleteAllGuardInstances();
        }

        // Despawns all barricades
        public void DespawnAllBarricades()
        {
            foreach (var barricade in Barricades.ToList())
            {
                barricade.RemoveFromWorld();
            }
            Barricades.Clear();
        }

        // Loads all guard templates for this camp from database
        public void LoadGuardTemplates()
        {
            GuardTemplates.Clear();

            var templates = GameServer.Database.SelectObjects<DbSupplyCampGuardTemplate>(
                DB.Column("CampID").IsEqualTo(CampID)
            );

            foreach (var template in templates)
            {
                GuardTemplates[template.GuardIndex] = template;
            }
        }

        // Loads specific guard template by guard index
        public DbSupplyCampGuardTemplate LoadGuardTemplate(byte guardIndex)
        {
            if (GuardTemplates.TryGetValue(guardIndex, out var template))
                return template;

            var dbTemplate = GameServer.Database.SelectObject<DbSupplyCampGuardTemplate>(
                DB.Column("CampID").IsEqualTo(CampID).And(DB.Column("GuardIndex").IsEqualTo(guardIndex))
            );

            if (dbTemplate != null)
                GuardTemplates[guardIndex] = dbTemplate;

            return dbTemplate;
        }

        // Loads barricade templates for specified tier
        public List<DbSupplyCampBarricade> LoadBarricadeTemplates(byte tier)
        {
            if (BarricadeTemplates.TryGetValue(tier, out var templates))
                return templates;

            var dbTemplates = GameServer.Database.SelectObjects<DbSupplyCampBarricade>(
                DB.Column("CampID").IsEqualTo(CampID).And(DB.Column("RequiredTier").IsEqualTo(tier))
            );

            var templateList = new List<DbSupplyCampBarricade>(dbTemplates);
            BarricadeTemplates[tier] = templateList;

            return templateList;
        }

        // Spawns all barricades for specified tier
        public void SpawnBarricadesForTier(byte tier)
        {
            var templates = LoadBarricadeTemplates(tier);

            foreach (var template in templates)
            {
                var barricade = new GameStaticItem();
                barricade.Model = template.ModelID;
                barricade.X = template.X;
                barricade.Y = template.Y;
                barricade.Z = template.Z;
                barricade.Heading = template.Heading;
                barricade.CurrentRegionID = CurrentRegionID;
                barricade.Name = template.Name ?? $"{CampName} Tier {tier} Barricade";
                barricade.Realm = Realm;

                barricade.AddToWorld();
                Barricades.Add(barricade);
            }

            if (templates.Count > 0)
                log.Info($"Spawned {templates.Count} barricades for tier {tier} at {CampName}");
        }

        // Loads existing barricades from database on server startup
        public void LoadExistingBarricades()
        {
            if (CurrentTier == 0)
                return;

            // Load barricades for all tiers up to current tier
            for (byte tier = 1; tier <= CurrentTier; tier++)
            {
                SpawnBarricadesForTier(tier);
            }
        }

        // Called when guard is killed
        public void OnGuardKilled(GameSupplyCampGuard guard, GameObject killer)
        {
            Guards.Remove(guard);
            UpdateGuardInstanceStatus(guard, false);

            // Fire guard killed event
            SupplyCampService.Instance.OnCampGuardKilled(this, guard, killer);

            log.Info($"Supply camp guard killed: {guard.Name} at {CampName} (index {guard.GuardIndex}) by {killer?.Name ?? "Unknown"}");
        }

        // Validates if player can start capturing
        public bool CanCapture(GamePlayer player, out string reason)
        {
            reason = string.Empty;

            if (!IsEnemyOf(player))
            {
                reason = "This camp belongs to your realm.";
                return false;
            }

            if (!IsPlayerInCaptureRadius(player))
            {
                reason = "You are too far from the camp.";
                return false;
            }

            if (player.InCombat)
            {
                reason = "You cannot capture while in combat!";
                return false;
            }

            if (IsCaptureInProgress)
            {
                reason = "This camp is already being captured!";
                return false;
            }

            return true;
        }

        // Starts capture process
        public void StartCapture(GamePlayer player)
        {
            IsCaptureInProgress = true;
            CapturingPlayer = player;

            player.Out.SendMessage($"You begin capturing {CampName}...", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            // Start capture timer
            var captureTimer = new CaptureTimer(this, player);
            captureTimer.Start(1);
        }

        // Called when camp is successfully captured
        public void OnCaptured(GamePlayer capturer)
        {
            eRealm oldRealm = Realm;
            Realm = capturer.Realm;

            // Reset all upgrades, guards, and barricades
            ResetUpgrades();

            // Destroy all supplies
            CurrentSupplies = 0;
            LastCaptureTime = DateTime.Now;
            IsCaptureInProgress = false;
            CapturingPlayer = null;

            // Notify capturer
            capturer.Out.SendMessage($"You have captured {CampName} for {Realm}!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
            capturer.Out.SendMessage($"You have captured {CampName}!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            // Broadcast to region
            foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (player != capturer)
                {
                    player.Out.SendMessage($"{CampName} has been captured by {Realm}!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
            }

            // Fire capture event
            SupplyCampService.Instance.OnCampCaptured(this, oldRealm, Realm, capturer);

            SaveToDatabase();
        }

        // Cancels ongoing capture
        public void CancelCapture(string reason)
        {
            if (!IsCaptureInProgress)
                return;

            if (CapturingPlayer != null)
            {
                CapturingPlayer.Out.SendMessage($"Capture interrupted: {reason}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            IsCaptureInProgress = false;
            CapturingPlayer = null;
        }

        // Spawns a guard at specified index using template
        public void SpawnGuard(byte guardIndex)
        {
            var template = LoadGuardTemplate(guardIndex);
            if (template == null)
            {
                log.Error($"No guard template found for camp {CampName} guard index {guardIndex}");
                return;
            }

            var guard = new GameSupplyCampGuard();
            guard.Camp = this;
            guard.GuardIndex = guardIndex;
            guard.Name = $"{CampName} Guard";
            guard.GuildName = $"{Realm} Guard";
            guard.X = template.SpawnX;
            guard.Y = template.SpawnY;
            guard.Z = template.SpawnZ;
            guard.Heading = template.SpawnHeading;
            guard.CurrentRegionID = CurrentRegionID;
            guard.Realm = Realm;
            guard.Level = 50;
            guard.Size = 50;
            guard.RespawnInterval = -1;
            guard.MaxSpeedBase = 200;
            guard.Model = GetGuardModel(Realm);
            EquipGuard(guard, Realm);

            guard.AddToWorld();
            Guards.Add(guard);

            CreateGuardInstance(guard);

            log.Info($"Spawned guard {guardIndex} at {CampName}");
        }

        // Despawns specific guard by index
        public void DespawnGuard(byte guardIndex)
        {
            var guard = Guards.FirstOrDefault(g => g.GuardIndex == guardIndex);
            if (guard == null)
                return;

            guard.RemoveFromWorld();
            Guards.Remove(guard);
            DeleteGuardInstance(guard);

            log.Info($"Despawned guard {guardIndex} from {CampName}");
        }

        // Loads existing guards from database on server startup
        public void LoadExistingGuards()
        {
            var instances = GameServer.Database.SelectObjects<DbSupplyCampGuardInstance>(
                DB.Column("CampID").IsEqualTo(CampID).And(DB.Column("IsAlive").IsEqualTo(true))
            );

            foreach (var instance in instances)
            {
                var template = LoadGuardTemplate(instance.GuardIndex);
                if (template == null)
                {
                    log.Warn($"Guard instance {instance.GuardInstanceID} has no template, deleting orphan");
                    GameServer.Database.DeleteObject(instance);
                    continue;
                }

                var guard = new GameSupplyCampGuard();
                guard.Camp = this;
                guard.GuardIndex = instance.GuardIndex;
                guard.GuardInstanceID = instance.InternalID;
                guard.Name = $"{CampName} Guard";
                guard.GuildName = $"{Realm} Guard";
                guard.X = template.SpawnX;
                guard.Y = template.SpawnY;
                guard.Z = template.SpawnZ;
                guard.Heading = template.SpawnHeading;
                guard.CurrentRegionID = CurrentRegionID;
                guard.Realm = Realm;
                guard.Level = 50;
                guard.Size = 50;
                guard.RespawnInterval = -1;
                guard.MaxSpeedBase = 200;
                guard.Model = GetGuardModel(Realm);
                EquipGuard(guard, Realm);

                guard.AddToWorld();
                Guards.Add(guard);
            }

            if (instances.Count > 0)
                log.Info($"Loaded {instances.Count} existing guards for {CampName}");
        }

        // Creates guard instance in database
        private void CreateGuardInstance(GameSupplyCampGuard guard)
        {
            var dbInstance = new DbSupplyCampGuardInstance
            {
                CampID = CampID,
                GuardIndex = guard.GuardIndex,
                InternalID = guard.InternalID,
                IsAlive = true,
                SpawnedAt = DateTime.Now
            };

            GameServer.Database.AddObject(dbInstance);
            guard.GuardInstanceID = dbInstance.InternalID;
        }

        // Updates guard instance status in database
        private void UpdateGuardInstanceStatus(GameSupplyCampGuard guard, bool isAlive)
        {
            var instance = GameServer.Database.SelectObject<DbSupplyCampGuardInstance>(
                DB.Column("CampID").IsEqualTo(CampID)
                    .And(DB.Column("GuardIndex").IsEqualTo(guard.GuardIndex))
                    .And(DB.Column("InternalID").IsEqualTo(guard.InternalID))
            );

            if (instance != null)
            {
                instance.IsAlive = isAlive;
                GameServer.Database.SaveObject(instance);
            }
        }

        // Deletes guard instance from database
        private void DeleteGuardInstance(GameSupplyCampGuard guard)
        {
            var instances = GameServer.Database.SelectObjects<DbSupplyCampGuardInstance>(
                DB.Column("CampID").IsEqualTo(CampID)
                    .And(DB.Column("GuardIndex").IsEqualTo(guard.GuardIndex))
            );

            foreach (var instance in instances)
            {
                GameServer.Database.DeleteObject(instance);
            }
        }

        // Deletes all guard instances from database
        private void DeleteAllGuardInstances()
        {
            var instances = GameServer.Database.SelectObjects<DbSupplyCampGuardInstance>(
                DB.Column("CampID").IsEqualTo(CampID)
            );

            foreach (var instance in instances)
            {
                GameServer.Database.DeleteObject(instance);
            }
        }

        private static ushort GetGuardModel(eRealm realm)
        {
            return realm switch
            {
                eRealm.Albion => 32,
                eRealm.Midgard => 158,
                eRealm.Hibernia => 334,
                _ => 32
            };
        }

        private static void EquipGuard(GameSupplyCampGuard guard, eRealm realm)
        {
            switch (realm)
            {
                case eRealm.Albion:
                    guard.Inventory = ClothingMgr.Albion_Fighter.CloneTemplate();
                    break;
                case eRealm.Midgard:
                    guard.Inventory = ClothingMgr.Midgard_Fighter.CloneTemplate();
                    break;
                case eRealm.Hibernia:
                    guard.Inventory = ClothingMgr.Hibernia_Fighter.CloneTemplate();
                    break;
            }
        }

        // Timer for capture progress
        private class CaptureTimer : ECSGameTimerWrapperBase
        {
            private readonly GameSupplyCamp _camp;
            private readonly GamePlayer _player;
            private readonly int _captureTime;
            private int _elapsed;

            public CaptureTimer(GameSupplyCamp camp, GamePlayer player) : base(player)
            {
                _camp = camp;
                _player = player;
                _captureTime = camp.GetCaptureTime();
                _elapsed = 0;
            }

            protected override int OnTick(ECSGameTimer timer)
            {
                if (_player == null || !_player.IsAlive || _player.ObjectState != GameObject.eObjectState.Active)
                {
                    _camp.CancelCapture("Player disconnected");
                    return 0;
                }

                if (_player.InCombat)
                {
                    _camp.CancelCapture("Entered combat");
                    return 0;
                }

                if (!_camp.IsPlayerInCaptureRadius(_player))
                {
                    _camp.CancelCapture("Moved too far away");
                    return 0;
                }

                _elapsed += 1000;

                // Show progress every 5 seconds
                if (_elapsed % 5000 == 0)
                {
                    int remaining = (_captureTime - _elapsed) / 1000;
                    _player.Out.SendMessage($"Capturing {_camp.CampName}... {remaining} seconds remaining", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }

                if (_elapsed >= _captureTime)
                {
                    _camp.OnCaptured(_player);
                    return 0;
                }

                // Continue ticking every second
                return 1000;
            }
        }
    }
}