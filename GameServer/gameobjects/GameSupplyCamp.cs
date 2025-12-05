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

        public int CampID { get; set; }
        public string CampName { get; set; }
        public new eRealm Realm { get; set; }
        public eRealm OriginalRealm { get; set; }

        public byte[] GuardSlots { get; set; }
        public byte[] BarricadeSlots { get; set; }
        public int TotalGuardsUnlocked { get; set; }
        public int TotalBarricadesUnlocked { get; set; }

        public int CurrentSupplies { get; set; }
        public int SupplyCapacity { get; set; }
        public int SupplyGenerationRate { get; set; }

        public List<GameSupplyCampGuard> Guards { get; set; }
        public Dictionary<byte, GameStaticItem> BarricadesBySlot { get; set; }
        public GameSupplyCampBanner BannerInteractive { get; set; }
        public GameStaticItem BannerVisual { get; set; }
        public Dictionary<byte, DbSupplyCampGuard> GuardTemplates { get; set; }
        public Dictionary<byte, List<DbSupplyCampBarricade>> BarricadeTemplates { get; set; }

        public int CaptureRadius { get; set; }
        public DateTime LastCaptureTime { get; set; }
        public bool IsCaptureInProgress { get; set; }
        public GamePlayer CapturingPlayer { get; set; }

        public GameSupplyCamp()
        {
            GuardSlots = new byte[3];
            BarricadeSlots = new byte[3];
            Guards = new List<GameSupplyCampGuard>();
            BarricadesBySlot = new Dictionary<byte, GameStaticItem>();
            GuardTemplates = new Dictionary<byte, DbSupplyCampGuard>();
            BarricadeTemplates = new Dictionary<byte, List<DbSupplyCampBarricade>>();
            SupplyCapacity = Properties.SUPPLY_CAMP_CAPACITY;
            SupplyGenerationRate = Properties.SUPPLY_CAMP_SUPPLIES_PER_TICK;
            CaptureRadius = 500;
            Model = 3411;
        }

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
            GuardSlots = ParseSlotString(dbCamp.GuardSlots);
            BarricadeSlots = ParseSlotString(dbCamp.BarricadeSlots);
            TotalGuardsUnlocked = dbCamp.TotalGuardsUnlocked;
            TotalBarricadesUnlocked = dbCamp.TotalBarricadesUnlocked;
            SupplyCapacity = dbCamp.SupplyCapacity;
            SupplyGenerationRate = dbCamp.SupplyGenerationRate;
            CurrentSupplies = dbCamp.CurrentSupplies;
            CaptureRadius = dbCamp.CaptureRadius;
            LastCaptureTime = dbCamp.LastCaptureTime;
        }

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
            m_dbCamp.GuardSlots = SerializeSlots(GuardSlots);
            m_dbCamp.BarricadeSlots = SerializeSlots(BarricadeSlots);
            m_dbCamp.TotalGuardsUnlocked = TotalGuardsUnlocked;
            m_dbCamp.TotalBarricadesUnlocked = TotalBarricadesUnlocked;
            m_dbCamp.SupplyCapacity = SupplyCapacity;
            m_dbCamp.SupplyGenerationRate = SupplyGenerationRate;
            m_dbCamp.CurrentSupplies = CurrentSupplies;
            m_dbCamp.CaptureRadius = CaptureRadius;
            m_dbCamp.LastCaptureTime = LastCaptureTime;

            GameServer.Database.SaveObject(m_dbCamp);
        }

        private byte[] ParseSlotString(string slotString)
        {
            if (string.IsNullOrEmpty(slotString))
                return new byte[3];

            var parts = slotString.Split(',');
            var slots = new byte[3];
            for (int i = 0; i < Math.Min(parts.Length, 3); i++)
            {
                byte.TryParse(parts[i], out slots[i]);
            }
            return slots;
        }

        private string SerializeSlots(byte[] slots)
        {
            return string.Join(",", slots);
        }

        public override bool AddToWorld()
        {
            if (!base.AddToWorld())
                return false;

            SpawnBanner();
            LoadGuardTemplates();
            LoadExistingGuards();
            // Barricades disabled for now - only guards active
            //LoadExistingBarricades();

            return true;
        }

        public override bool RemoveFromWorld()
        {
            DespawnBanner();
            return base.RemoveFromWorld();
        }

        private void SpawnBanner()
        {
            DespawnBanner();

            BannerInteractive = new GameSupplyCampBanner(this);
            BannerInteractive.Model = 2072;
            BannerInteractive.X = X;
            BannerInteractive.Y = Y;
            BannerInteractive.Z = Z;
            BannerInteractive.Heading = Heading;
            BannerInteractive.CurrentRegionID = CurrentRegionID;
            BannerInteractive.Name = $"{CampName} Banner";
            BannerInteractive.Realm = Realm;
            BannerInteractive.AddToWorld();

            BannerVisual = new GameStaticItem();
            BannerVisual.Model = GetBannerModel(Realm);
            BannerVisual.X = X;
            BannerVisual.Y = Y;
            BannerVisual.Z = Z;
            BannerVisual.Heading = Heading;
            BannerVisual.CurrentRegionID = CurrentRegionID;
            BannerVisual.Name = $"{GlobalConstants.RealmToName(Realm)} Banner";
            BannerVisual.Realm = Realm;
            BannerVisual.AddToWorld();
        }

        private void DespawnBanner()
        {
            if (BannerInteractive != null)
            {
                BannerInteractive.RemoveFromWorld();
                BannerInteractive = null;
            }

            if (BannerVisual != null)
            {
                BannerVisual.RemoveFromWorld();
                BannerVisual = null;
            }
        }

        private void UpdateBannerRealm()
        {
            if (BannerInteractive != null)
            {
                BannerInteractive.Realm = Realm;
            }

            if (BannerVisual != null)
            {
                BannerVisual.Model = GetBannerModel(Realm);
                BannerVisual.Realm = Realm;
                BannerVisual.Name = $"{GlobalConstants.RealmToName(Realm)} Banner";
            }
        }

        private static ushort GetBannerModel(eRealm realm)
        {
            return realm switch
            {
                eRealm.Albion => 464,
                eRealm.Midgard => 465,
                eRealm.Hibernia => 466,
                _ => 464
            };
        }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            if (IsEnemyOf(player))
            {
                player.Out.SendMessage("This camp belongs to an enemy realm.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return true;
            }

            if (CurrentSupplies == 0)
            {
                player.Out.SendMessage("This camp has no supplies available.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return true;
            }

            int playerCapacity = SupplyCurrency.GetPlayerCapacity(player);
            int playerCurrent = SupplyCurrency.GetPlayerSupplies(player);
            int playerSpace = playerCapacity - playerCurrent;

            if (playerSpace == 0)
            {
                player.Out.SendMessage("You are at maximum supply capacity!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return true;
            }

            int toWithdraw = Math.Min(CurrentSupplies, playerSpace);
            CurrentSupplies -= toWithdraw;
            SupplyCurrency.AddSupplies(player, toWithdraw);
            SaveToDatabase();

            player.Out.SendMessage($"You withdrew {toWithdraw} supplies from {CampName}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"Camp supplies: {CurrentSupplies}/{SupplyCapacity}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"Your supplies: {playerCurrent + toWithdraw}/{playerCapacity}", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            SupplyCampService.Instance.OnSupplyWithdrawn(this, player, toWithdraw);

            return true;
        }

        public bool UnlockGuardSlot(GamePlayer player, int slotIndex, int cost)
        {
            if (slotIndex < 0 || slotIndex >= GuardSlots.Length)
                return false;

            if (GuardSlots[slotIndex] != 0)
            {
                player.Out.SendMessage("This slot is already unlocked!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (CurrentSupplies < cost)
            {
                player.Out.SendMessage($"This camp needs {cost} supplies! (Currently: {CurrentSupplies})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            CurrentSupplies -= cost;
            GuardSlots[slotIndex] = 1;
            TotalGuardsUnlocked++; // Increment total (never decreases)
            SpawnGuard((byte)slotIndex);
            SaveToDatabase();

            player.Out.SendMessage($"Guard Slot {slotIndex + 1} unlocked!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            BroadcastToRealm($"{player.Name} unlocked a guard slot at {CampName}!");

            return true;
        }

        public bool UnlockBarricadeSlot(GamePlayer player, int slotIndex, int cost)
        {
            // Barricades disabled - silently return false
            return false;

            //if (slotIndex < 0 || slotIndex >= BarricadeSlots.Length)
            //    return false;

            //if (BarricadeSlots[slotIndex] != 0)
            //{
            //    player.Out.SendMessage("This slot is already unlocked!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            //    return false;
            //}

            //if (CurrentSupplies < cost)
            //{
            //    player.Out.SendMessage($"This camp needs {cost} supplies! (Currently: {CurrentSupplies})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            //    return false;
            //}

            //CurrentSupplies -= cost;
            //BarricadeSlots[slotIndex] = 1;
            //TotalBarricadesUnlocked++; // Increment total (never decreases)
            //SpawnBarricade((byte)slotIndex, 1);
            //SaveToDatabase();

            //player.Out.SendMessage($"Barricade Slot {slotIndex + 1} unlocked!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            //BroadcastToRealm($"{player.Name} unlocked a barricade slot at {CampName}!");

            //return true;
        }

        public bool UpgradeBarricadeSlot(GamePlayer player, int slotIndex, int cost)
        {
            // Barricades disabled - silently return false
            return false;

            //if (slotIndex < 0 || slotIndex >= BarricadeSlots.Length)
            //    return false;

            //if (BarricadeSlots[slotIndex] == 0)
            //{
            //    player.Out.SendMessage("This slot must be unlocked first!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            //    return false;
            //}

            //if (BarricadeSlots[slotIndex] >= 2)
            //{
            //    player.Out.SendMessage("This barricade is already at maximum level!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            //    return false;
            //}

            //if (CurrentSupplies < cost)
            //{
            //    player.Out.SendMessage($"This camp needs {cost} supplies! (Currently: {CurrentSupplies})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            //    return false;
            //}

            //CurrentSupplies -= cost;
            //BarricadeSlots[slotIndex]++;

            //DespawnBarricade((byte)slotIndex);
            //SpawnBarricade((byte)slotIndex, BarricadeSlots[slotIndex]);
            //SaveToDatabase();

            //player.Out.SendMessage($"Barricade Slot {slotIndex + 1} upgraded to level {BarricadeSlots[slotIndex]}!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            //BroadcastToRealm($"{player.Name} upgraded a barricade at {CampName}!");

            //return true;
        }

        public int GetGuardSlotCost(int slotIndex)
        {
            // Cost based on total guards ever unlocked (never decreases)
            return TotalGuardsUnlocked switch
            {
                0 => Properties.SUPPLY_CAMP_UPGRADE_TIER1_COST,  // First unlock: 100
                1 => Properties.SUPPLY_CAMP_UPGRADE_TIER2_COST,  // Second unlock: 150
                2 => Properties.SUPPLY_CAMP_UPGRADE_TIER3_COST,  // Third unlock: 200
                _ => 0
            };
        }

        public int GetBarricadeSlotCost(int slotIndex)
        {
            // Cost based on total barricades ever unlocked (never decreases)
            return TotalBarricadesUnlocked switch
            {
                0 => Properties.SUPPLY_CAMP_UPGRADE_TIER1_COST,  // First unlock: 100
                1 => Properties.SUPPLY_CAMP_UPGRADE_TIER2_COST,  // Second unlock: 150
                2 => Properties.SUPPLY_CAMP_UPGRADE_TIER3_COST,  // Third unlock: 200
                _ => 0
            };
        }

        public int GetBarricadeUpgradeCost(int currentLevel)
        {
            return currentLevel == 1 ? Properties.SUPPLY_CAMP_UPGRADE_TIER2_COST : 0;
        }

        private void BroadcastToRealm(string message)
        {
            foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (player.Realm == Realm)
                {
                    player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
        }

        public void GenerateSupplies(int amount)
        {
            if (amount <= 0)
                return;

            CurrentSupplies = Math.Min(CurrentSupplies + amount, SupplyCapacity);
            SaveToDatabase();
        }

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

        public bool IsEnemyOf(GamePlayer player)
        {
            return player.Realm != Realm;
        }

        public bool IsPlayerInCaptureRadius(GamePlayer player)
        {
            return this.IsWithinRadius(player, CaptureRadius);
        }

        public int GetCaptureTime()
        {
            // Capture time based on total guards ever unlocked (never decreases, even if guards die)
            return TotalGuardsUnlocked switch
            {
                0 => Properties.SUPPLY_CAMP_CAPTURE_TIME_TIER0 * 1000,
                1 => Properties.SUPPLY_CAMP_CAPTURE_TIME_TIER1 * 1000,
                2 => Properties.SUPPLY_CAMP_CAPTURE_TIME_TIER2 * 1000,
                3 => Properties.SUPPLY_CAMP_CAPTURE_TIME_TIER3 * 1000,
                _ => Properties.SUPPLY_CAMP_CAPTURE_TIME_TIER0 * 1000
            };
        }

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

            if (player.IsStealthed)
            {
                reason = "You cannot capture while stealthed!";
                return false;
            }

            if (IsCaptureInProgress)
            {
                reason = "This camp is already being captured!";
                return false;
            }

            return true;
        }

        public void StartCapture(GamePlayer player)
        {
            IsCaptureInProgress = true;
            CapturingPlayer = player;

            player.Out.SendMessage($"You begin capturing {CampName}...", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            var captureTimer = new CaptureTimer(this, player);
            captureTimer.Start(1);
        }

        public void OnCaptured(GamePlayer capturer)
        {
            eRealm oldRealm = Realm;
            Realm = capturer.Realm;

            ResetUpgrades();
            UpdateBannerRealm();
            CurrentSupplies = 0;
            LastCaptureTime = DateTime.Now;
            IsCaptureInProgress = false;
            CapturingPlayer = null;

            capturer.Out.SendMessage($"You have captured {CampName} for {GlobalConstants.RealmToName(Realm)}!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
            capturer.Out.SendMessage($"You have captured {CampName}!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (player != capturer)
                {
                    player.Out.SendMessage($"{CampName} has been captured by {GlobalConstants.RealmToName(Realm)}!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
            }

            SupplyCampService.Instance.OnCampCaptured(this, oldRealm, Realm, capturer);

            SaveToDatabase();
        }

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

        public void ResetUpgrades()
        {
            DespawnAllGuards();
            DespawnAllBarricades();

            GuardSlots = new byte[3];
            BarricadeSlots = new byte[3];
            TotalGuardsUnlocked = 0;
            TotalBarricadesUnlocked = 0;
        }

        public void DespawnAllGuards()
        {
            foreach (var guard in Guards.ToList())
            {
                guard.RemoveFromWorld();
            }
            Guards.Clear();
            DeleteAllGuardInstances();
        }

        public void DespawnAllBarricades()
        {
            foreach (var kvp in BarricadesBySlot.ToList())
            {
                kvp.Value.RemoveFromWorld();
            }
            BarricadesBySlot.Clear();
        }

        public void LoadGuardTemplates()
        {
            GuardTemplates.Clear();

            var templates = GameServer.Database.SelectObjects<DbSupplyCampGuard>(
                DB.Column("CampID").IsEqualTo(CampID)
            );

            foreach (var template in templates)
            {
                GuardTemplates[template.GuardIndex] = template;
            }
        }

        public DbSupplyCampGuard LoadGuardTemplate(byte guardIndex)
        {
            if (GuardTemplates.TryGetValue(guardIndex, out var template))
                return template;

            var dbTemplate = GameServer.Database.SelectObject<DbSupplyCampGuard>(
                DB.Column("CampID").IsEqualTo(CampID).And(DB.Column("GuardIndex").IsEqualTo(guardIndex))
            );

            if (dbTemplate != null)
                GuardTemplates[guardIndex] = dbTemplate;

            return dbTemplate;
        }

        public List<DbSupplyCampBarricade> LoadBarricadeTemplates(byte slotIndex, byte level)
        {
            var dbTemplates = GameServer.Database.SelectObjects<DbSupplyCampBarricade>(
                DB.Column("CampID").IsEqualTo(CampID)
                    .And(DB.Column("RequiredTier").IsEqualTo(slotIndex))
            );

            return new List<DbSupplyCampBarricade>(dbTemplates);
        }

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
            guard.GuildName = $"{GlobalConstants.RealmToName(Realm)} Guard";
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

        public void SpawnBarricade(byte slotIndex, byte level)
        {
            var template = LoadBarricadeTemplate(slotIndex);
            if (template == null)
            {
                log.Warn($"No barricade template found for camp {CampName} slot {slotIndex}");
                return;
            }

            var barricade = new GameStaticItem();
            barricade.Model = GetBarricadeModel(level);
            barricade.X = template.X;
            barricade.Y = template.Y;
            barricade.Z = template.Z;
            barricade.Heading = template.Heading;
            barricade.CurrentRegionID = CurrentRegionID;
            barricade.Name = $"{CampName} Barricade (Slot {slotIndex + 1}, Level {level})";
            barricade.Realm = Realm;

            barricade.AddToWorld();
            BarricadesBySlot[slotIndex] = barricade;

            log.Info($"Spawned barricade for slot {slotIndex} level {level} at {CampName}");
        }

        public void DespawnBarricade(byte slotIndex)
        {
            if (BarricadesBySlot.TryGetValue(slotIndex, out var barricade))
            {
                barricade.RemoveFromWorld();
                BarricadesBySlot.Remove(slotIndex);
                log.Info($"Despawned barricade from slot {slotIndex} at {CampName}");
            }
        }

        private DbSupplyCampBarricade LoadBarricadeTemplate(byte slotIndex)
        {
            var templates = GameServer.Database.SelectObjects<DbSupplyCampBarricade>(
                DB.Column("CampID").IsEqualTo(CampID)
                    .And(DB.Column("RequiredTier").IsEqualTo(slotIndex))
            );

            return templates.FirstOrDefault();
        }

        public void LoadExistingGuards()
        {
            for (byte i = 0; i < GuardSlots.Length; i++)
            {
                if (GuardSlots[i] == 1)
                {
                    var template = LoadGuardTemplate(i);
                    if (template != null && template.IsAlive)
                    {
                        SpawnGuard(i);
                    }
                }
            }
        }

        public void LoadExistingBarricades()
        {
            for (byte i = 0; i < BarricadeSlots.Length; i++)
            {
                if (BarricadeSlots[i] > 0)
                {
                    SpawnBarricade(i, BarricadeSlots[i]);
                }
            }
        }

        public void OnGuardKilled(GameSupplyCampGuard guard, GameObject killer)
        {
            Guards.Remove(guard);
            UpdateGuardInstanceStatus(guard, false);

            // Reset slot to 0 so it can be re-unlocked (but TotalGuardsUnlocked stays the same)
            GuardSlots[guard.GuardIndex] = 0;
            SaveToDatabase();

            SupplyCampService.Instance.OnCampGuardKilled(this, guard, killer);

            log.Info($"Supply camp guard killed: {guard.Name} at {CampName} (index {guard.GuardIndex}) by {killer?.Name ?? "Unknown"}");
        }

        private void CreateGuardInstance(GameSupplyCampGuard guard)
        {
            var guardData = LoadGuardTemplate(guard.GuardIndex);
            if (guardData != null)
            {
                guardData.IsAlive = true;
                guardData.InternalID = guard.InternalID;
                guardData.SpawnedAt = DateTime.Now;
                GameServer.Database.SaveObject(guardData);
                guard.GuardInstanceID = guardData.InternalID;
            }
        }

        private void UpdateGuardInstanceStatus(GameSupplyCampGuard guard, bool isAlive)
        {
            var guardData = LoadGuardTemplate(guard.GuardIndex);
            if (guardData != null)
            {
                guardData.IsAlive = isAlive;
                GameServer.Database.SaveObject(guardData);
            }
        }

        private void DeleteGuardInstance(GameSupplyCampGuard guard)
        {
            var guardData = LoadGuardTemplate(guard.GuardIndex);
            if (guardData != null)
            {
                guardData.IsAlive = false;
                guardData.InternalID = string.Empty;
                GameServer.Database.SaveObject(guardData);
            }
        }

        private void DeleteAllGuardInstances()
        {
            foreach (var guardData in GuardTemplates.Values)
            {
                guardData.IsAlive = false;
                guardData.InternalID = string.Empty;
                GameServer.Database.SaveObject(guardData);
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

        private static ushort GetBarricadeModel(byte level)
        {
            return level switch
            {
                1 => 4222,
                2 => 4221,
                _ => 4222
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

                return 1000;
            }
        }
    }

    public class GameSupplyCampBanner : GameStaticItem
    {
        public GameSupplyCamp Camp { get; set; }

        public GameSupplyCampBanner(GameSupplyCamp camp)
        {
            Camp = camp;
        }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            if (Camp == null)
                return false;

            if (Camp.IsEnemyOf(player))
            {
                ShowEnemyInfo(player);
                if (Camp.CanCapture(player, out string reason))
                {
                    Camp.StartCapture(player);
                }
                else
                {
                    player.Out.SendMessage(reason, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
            else
            {
                ShowFriendlyMenu(player);
            }

            return true;
        }

        private void ShowEnemyInfo(GamePlayer player)
        {
            player.Out.SendMessage($"Supply Camp: {Camp.CampName}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"Realm: {GlobalConstants.RealmToName(Camp.Realm)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"Guards: {Camp.Guards.Count}/3", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"Supplies: {Camp.CurrentSupplies}/{Camp.SupplyCapacity}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private void ShowFriendlyMenu(GamePlayer player)
        {
            player.Out.SendMessage($"Supply Camp: {Camp.CampName}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"Realm: {GlobalConstants.RealmToName(Camp.Realm)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"Guards: {Camp.Guards.Count}/3", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"Supplies: {Camp.CurrentSupplies}/{Camp.SupplyCapacity}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            player.Out.SendMessage("Guard Slots:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            for (int i = 0; i < Camp.GuardSlots.Length; i++)
            {
                if (Camp.GuardSlots[i] == 0)
                {
                    int cost = Camp.GetGuardSlotCost(i);
                    player.Out.SendMessage($"  Slot {i + 1}: Empty (Cost: {cost} supplies)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    player.Out.SendMessage($"  Slot {i + 1}: Guard Active", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }

            // Barricades disabled - hide from player UI
            //player.Out.SendMessage("", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            //player.Out.SendMessage("Barricade Slots:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            //for (int i = 0; i < Camp.BarricadeSlots.Length; i++)
            //{
            //    if (Camp.BarricadeSlots[i] == 0)
            //    {
            //        int cost = Camp.GetBarricadeSlotCost(i);
            //        player.Out.SendMessage($"  Slot {i + 1}: Empty (Cost: {cost} supplies)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            //    }
            //    else if (Camp.BarricadeSlots[i] >= 2)
            //    {
            //        player.Out.SendMessage($"  Slot {i + 1}: Level {Camp.BarricadeSlots[i]} (Max Level)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            //    }
            //    else
            //    {
            //        int upgradeCost = Camp.GetBarricadeUpgradeCost(Camp.BarricadeSlots[i]);
            //        player.Out.SendMessage($"  Slot {i + 1}: Level {Camp.BarricadeSlots[i]} (Upgrade: {upgradeCost} supplies)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            //    }
            //}

            player.Out.SendMessage("", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("Commands: /camp guard <1-3>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}