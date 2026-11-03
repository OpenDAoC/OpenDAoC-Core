using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public class GameSupplyCamp : GameStaticItem
    {
        private const int MERCHANT_OFFSET = 250;
        private const int GUARD_OFFSET = 250;

        /// <summary>DbSupplyCampGuard row that holds the siege merchant spawn position.</summary>
        public const byte MERCHANT_INDEX = 0;

        /// <summary>Index used for the implicit guard spawned when a camp has no guard rows.</summary>
        public const byte FALLBACK_GUARD_INDEX = 1;

        internal const int SUPPLY_LINES_DURATION_MS = 20 * 60 * 1000;

        private DbSupplyCamp m_dbCamp;
        private ResourceGenerationTimer m_resourceTimer;

        /// <summary>How close a group member must be to share in the capture. Matches a scouting post.</summary>
        public const ushort CAPTURE_CREDIT_RADIUS = 2000;

        public int CampID { get; set; }
        public string CampName { get; set; }
        public new eRealm Realm { get; set; }
        public eRealm OriginalRealm { get; set; }

        public List<GameSupplyCampGuard> Guards { get; set; }
        public GameSupplyCampBanner BannerInteractive { get; set; }
        public GameStaticItem BannerVisual { get; set; }
        public GameCampSiegeMerchant Merchant { get; set; }
        public Dictionary<byte, DbSupplyCampGuard> GuardTemplates { get; set; }

        public int CaptureRadius { get; set; }
        public DateTime LastCaptureTime { get; set; }
        public int LinkedKeepID { get; set; }

        public GameSupplyCamp()
        {
            Guards = new List<GameSupplyCampGuard>();
            GuardTemplates = new Dictionary<byte, DbSupplyCampGuard>();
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
            Model = dbCamp.Model != 0 ? dbCamp.Model : (ushort)3411;
            Realm = (eRealm)dbCamp.Realm;
            OriginalRealm = (eRealm)dbCamp.OriginalRealm;
            CaptureRadius = dbCamp.CaptureRadius;
            LastCaptureTime = dbCamp.LastCaptureTime;
            LinkedKeepID = dbCamp.LinkedKeepID;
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
            m_dbCamp.CaptureRadius = CaptureRadius;
            m_dbCamp.LastCaptureTime = LastCaptureTime;
            m_dbCamp.LinkedKeepID = LinkedKeepID;

            GameServer.Database.SaveObject(m_dbCamp);
        }

        public override bool AddToWorld()
        {
            if (!base.AddToWorld())
                return false;

            SpawnBanner();
            LoadGuardTemplates();
            SpawnAllGuards();
            SpawnMerchant();

            m_resourceTimer = new ResourceGenerationTimer(this);
            m_resourceTimer.Start(GetCurrentResourceIntervalMs());

            return true;
        }

        public override bool RemoveFromWorld()
        {
            m_resourceTimer?.Stop();
            m_resourceTimer = null;
            DespawnBanner();
            DespawnAllGuards();
            DespawnMerchant();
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

        public void UpdateBannerRealm()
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

        public void SpawnMerchant()
        {
            DespawnMerchant();

            if (Realm == eRealm.None)
                return;

            Merchant = new GameCampSiegeMerchant(this);

            if (GuardTemplates.TryGetValue(MERCHANT_INDEX, out DbSupplyCampGuard template))
            {
                Merchant.X = template.SpawnX;
                Merchant.Y = template.SpawnY;
                Merchant.Z = template.SpawnZ;
                Merchant.Heading = template.SpawnHeading;
            }
            else
            {
                Merchant.X = X - MERCHANT_OFFSET;
                Merchant.Y = Y;
                Merchant.Z = Z;
                Merchant.Heading = Heading;
            }

            Merchant.CurrentRegionID = CurrentRegionID;
            Merchant.ConfigureForRealm(Realm);
            Merchant.AddToWorld();
        }

        public void DespawnMerchant()
        {
            if (Merchant == null)
                return;

            Merchant.RemoveFromWorld();
            Merchant = null;
        }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            ShowCampStatus(player);
            return true;
        }

        public bool IsGuardAlive => Guards.Any(g => g.IsAlive);

        public int AliveGuardCount => Guards.Count(g => g.IsAlive);

        public int ExpectedGuardCount => Math.Max(1, GuardTemplates.Count(t => t.Key != MERCHANT_INDEX));

        public bool IsMerchantAlive => Merchant != null && Merchant.IsAlive;

        public void ShowCampStatus(GamePlayer player)
        {
            player.Out.SendMessage($"=== {CampName} ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"Controlled by: {GlobalConstants.RealmToName(Realm)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"Guards: {AliveGuardCount}/{ExpectedGuardCount} alive", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"Siege merchant: {(IsMerchantAlive ? "alive" : "slain")}", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            if (Realm != eRealm.None && !IsEnemyOf(player))
            {
                double rate = RelicBonusPolicy.GetCampResourceRateMultiplier(RelicMgr.GetRealmState(Realm), Properties.RELIC_CAMP_RESOURCE_RATE_PERCENT);
                string relicNote = rate > 1.0 ? $", {(rate - 1.0) * 100.0:0.#}% faster for your realm's enemy relics" : string.Empty;
                player.Out.SendMessage($"Resources: {FrontierResourceStore.GetCampTotal(this)}/{FrontierResourceStore.GetCampCapacity()}, one every {GetCurrentResourceIntervalMs() / 1000.0:0.#}s{relicNote}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            int immunity = GetCaptureImmunityRemaining();

            if (immunity > 0)
                player.Out.SendMessage($"The siege merchant is fortified for another {FormatDuration(immunity)}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            else if (IsGuardAlive)
                player.Out.SendMessage("The camp's guards shield the siege merchant, reducing damage against it by 95% until they are slain.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            else if (IsEnemyOf(player))
                player.Out.SendMessage("Slay the siege merchant to capture this camp.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public static string FormatDuration(int seconds)
        {
            int minutes = seconds / 60;
            return minutes > 0 ? $"{minutes}m {seconds % 60}s" : $"{seconds}s";
        }

        public bool IsEnemyOf(GamePlayer player)
        {
            return player.Realm != Realm;
        }

        public bool IsPlayerInCaptureRadius(GamePlayer player)
        {
            return this.IsWithinRadius(player, CaptureRadius);
        }

        /// <summary>
        /// Gets the remaining post-capture immunity in seconds, or 0 if the camp can be attacked
        /// </summary>
        public int GetCaptureImmunityRemaining()
        {
            if (LastCaptureTime == DateTime.MinValue)
                return 0;

            DateTime immunityEnd = LastCaptureTime.AddSeconds(Properties.CAMP_CAPTURE_IMMUNITY);

            if (DateTime.Now >= immunityEnd)
                return 0;

            return (int)(immunityEnd - DateTime.Now).TotalSeconds;
        }

        public void OnCaptured(GamePlayer capturer)
        {
            eRealm oldRealm = Realm;
            Realm = capturer.Realm;
            LastCaptureTime = DateTime.Now;

            UpdateBannerRealm();
            DespawnAllGuards();
            SpawnAllGuards();
            SpawnMerchant();

            capturer.Out.SendMessage($"You have captured {CampName} for {GlobalConstants.RealmToName(Realm)}!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
            capturer.Out.SendMessage($"You have captured {CampName}!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (player != capturer)
                {
                    player.Out.SendMessage($"{CampName} has been captured by {GlobalConstants.RealmToName(Realm)}!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
            }

            AwardCaptureStanding(capturer);

            SupplyCampService.Instance.OnCampCaptured(this, oldRealm, Realm, capturer);

            List<GamePlayer> participants = GetCaptureParticipants(capturer);

            ApplyCaptureBuffs(participants);

            KeepSiegeService.OnLinkedCampCaptured(LinkedKeepID, capturer, participants);

            SaveToDatabase();
        }

        private void ApplyCaptureBuffs(List<GamePlayer> participants)
        {
            foreach (GamePlayer player in participants)
            {
                ECSGameEffectFactory.Create(
                    new(player, SUPPLY_LINES_DURATION_MS, 1),
                    static (in ECSGameEffectInitParams i) => new SupplyLinesECSEffect(i));
            }
        }

        /// <summary>
        /// Credits the capture to the capturer and to the group that helped take it. A group member
        /// earns it only from inside the credit radius, so nobody is carried by a group they were
        /// not standing with, and only the capturer is credited from outside it.
        /// </summary>
        private void AwardCaptureStanding(GamePlayer capturer)
        {
            RealmStandingService.AwardSource(capturer, EStandingSource.SupplyCampCapture);

            Group group = capturer.Group;

            if (group == null)
                return;

            foreach (GamePlayer player in GetPlayersInRadius(CAPTURE_CREDIT_RADIUS))
            {
                if (player != capturer && player.Group == group && player.Realm == Realm)
                    RealmStandingService.AwardSource(player, EStandingSource.SupplyCampCapture);
            }
        }

        /// <summary>
        /// Every player of the capturing realm holding the camp, plus the capturer even if they
        /// are standing at the edge of the credit radius.
        /// </summary>
        private List<GamePlayer> GetCaptureParticipants(GamePlayer capturer)
        {
            List<GamePlayer> participants = new();

            foreach (GamePlayer player in GetPlayersInRadius((ushort)Properties.CAMP_SIEGE_RADIUS))
            {
                if (player.Realm != Realm)
                    continue;

                participants.Add(player);
            }

            if (!participants.Contains(capturer))
                participants.Add(capturer);

            return participants;
        }

        /// <summary>
        /// Puts the camp back into a clean owned state: fresh guards and merchant, no immunity.
        /// </summary>
        public void Reset()
        {
            LastCaptureTime = DateTime.MinValue;

            UpdateBannerRealm();
            DespawnAllGuards();
            SpawnAllGuards();
            SpawnMerchant();

            SaveToDatabase();
        }

        public void DespawnAllGuards()
        {
            foreach (var guard in Guards.ToList())
            {
                guard.RemoveFromWorld();
            }

            Guards.Clear();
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

        public void SpawnAllGuards()
        {
            var guardIndexes = GuardTemplates.Keys.Where(i => i != MERCHANT_INDEX).OrderBy(i => i).ToList();

            if (guardIndexes.Count == 0)
            {
                SpawnGuard(FALLBACK_GUARD_INDEX);
                return;
            }

            foreach (byte guardIndex in guardIndexes)
                SpawnGuard(guardIndex);
        }

        public void SpawnGuard(byte guardIndex)
        {
            if (Realm == eRealm.None || guardIndex == MERCHANT_INDEX)
                return;

            if (Guards.Any(g => g.GuardIndex == guardIndex))
                return;

            var guard = new GameSupplyCampGuard();
            guard.Camp = this;
            guard.GuardIndex = guardIndex;
            guard.Name = $"{CampName} Guard";
            guard.GuildName = $"{GlobalConstants.RealmToName(Realm)} Guard";

            if (GuardTemplates.TryGetValue(guardIndex, out DbSupplyCampGuard template))
            {
                guard.X = template.SpawnX;
                guard.Y = template.SpawnY;
                guard.Z = template.SpawnZ;
                guard.Heading = template.SpawnHeading;
            }
            else
            {
                guard.X = X;
                guard.Y = Y + GUARD_OFFSET;
                guard.Z = Z;
                guard.Heading = Heading;
            }

            guard.CurrentRegionID = CurrentRegionID;
            guard.Realm = Realm;
            guard.Level = 51;
            guard.Size = 50;
            guard.RespawnInterval = -1;
            guard.MaxSpeedBase = 200;
            guard.Model = GetGuardModel(Realm);
            EquipDefender(guard, Realm);

            guard.AddToWorld();
            Guards.Add(guard);
        }

        public void DespawnGuard(byte guardIndex)
        {
            var guard = Guards.FirstOrDefault(g => g.GuardIndex == guardIndex);
            if (guard == null)
                return;

            guard.RemoveFromWorld();
            Guards.Remove(guard);
        }

        public void OnGuardKilled(GameSupplyCampGuard guard, GameObject killer)
        {
            Guards.Remove(guard);

            SupplyCampService.Instance.OnCampGuardKilled(this, guard, killer);

            byte guardIndex = guard.GuardIndex;
            StartDefenderRespawnTimer(camp => camp.SpawnGuard(guardIndex));
        }

        public void OnMerchantKilled(GameObject killer)
        {
            SupplyCampService.Instance.OnCampMerchantKilled(this, killer);

            StartDefenderRespawnTimer(camp => camp.RespawnMerchantIfDead());
        }

        public void RespawnMerchantIfDead()
        {
            if (Merchant == null || !Merchant.IsAlive)
                SpawnMerchant();
        }

        private void StartDefenderRespawnTimer(Action<GameSupplyCamp> respawn)
        {
            new DefenderRespawnTimer(this, respawn).Start(Math.Max(1, Properties.CAMP_GUARD_RESPAWN_TIME) * 1000);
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

        public static void EquipDefender(GameNPC defender, eRealm realm)
        {
            switch (realm)
            {
                case eRealm.Albion:
                    defender.Inventory = ClothingMgr.Albion_Fighter.CloneTemplate();
                    break;
                case eRealm.Midgard:
                    defender.Inventory = ClothingMgr.Midgard_Fighter.CloneTemplate();
                    break;
                case eRealm.Hibernia:
                    defender.Inventory = ClothingMgr.Hibernia_Fighter.CloneTemplate();
                    break;
            }

            defender.InitializeActiveWeaponFromInventory();
        }

        private class DefenderRespawnTimer : ECSGameTimerWrapperBase
        {
            private readonly GameSupplyCamp _camp;
            private readonly Action<GameSupplyCamp> _respawn;

            public DefenderRespawnTimer(GameSupplyCamp camp, Action<GameSupplyCamp> respawn) : base(camp)
            {
                _camp = camp;
                _respawn = respawn;
            }

            protected override int OnTick(ECSGameTimer timer)
            {
                if (_camp.ObjectState == GameObject.eObjectState.Active)
                    _respawn(_camp);

                return 0;
            }
        }

        private static int GetResourceIntervalMs()
        {
            return Math.Max(1, Properties.CAMP_RESOURCE_INTERVAL) * 1000;
        }

        /// <summary>
        /// The time until this camp's next resource. The enemy relics of the realm holding it speed
        /// it up, read each time a resource is made so a relic changing hands counts from the next one.
        /// </summary>
        private int GetCurrentResourceIntervalMs()
        {
            return RelicBonusPolicy.GetCampResourceIntervalMs(
                baseIntervalMs: GetResourceIntervalMs(),
                state: RelicMgr.GetRealmState(Realm),
                percentPerEnemyRelic: Properties.RELIC_CAMP_RESOURCE_RATE_PERCENT);
        }

        private void GenerateResource()
        {
            if (Realm != eRealm.None)
                FrontierResourceStore.GenerateCampResources(this, FrontierMobilityPolicy.GetFrontierRealm(CurrentRegionID), 1);
        }

        private class ResourceGenerationTimer : ECSGameTimerWrapperBase
        {
            private readonly GameSupplyCamp _camp;

            public ResourceGenerationTimer(GameSupplyCamp camp) : base(camp)
            {
                _camp = camp;
            }

            protected override int OnTick(ECSGameTimer timer)
            {
                _camp.GenerateResource();
                return _camp.GetCurrentResourceIntervalMs();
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

            Camp.ShowCampStatus(player);
            return true;
        }
    }
}
