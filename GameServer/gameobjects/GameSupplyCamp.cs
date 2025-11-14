using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public class GameSupplyCamp : GameStaticItem
    {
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
        public List<object> Guards { get; set; }
        public List<GameObject> Barricades { get; set; }

        // Capture
        public int CaptureRadius { get; set; }
        public DateTime LastCaptureTime { get; set; }
        public bool IsCaptureInProgress { get; set; }
        public GamePlayer CapturingPlayer { get; set; }

        public GameSupplyCamp()
        {
            UpgradeContributors = new Dictionary<string, int>();
            Guards = new List<object>();
            Barricades = new List<GameObject>();
            CurrentTier = 0;
            SupplyCapacity = Properties.SUPPLY_CAMP_CAPACITY;
            SupplyGenerationRate = Properties.SUPPLY_CAMP_SUPPLIES_PER_TICK;
            CaptureRadius = 500;
            Model = 665; // Default supply crate model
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

            // Future: Load guards and barricades here (Phases 9-12)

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
                player.Out.SendMessage($"Tier: {CurrentTier}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage($"Supplies: {CurrentSupplies}/{SupplyCapacity}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage($"Upgrade Progress: {UpgradeProgress}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                // Future: Implement friendly menu (Phase 16)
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
            CurrentTier = 0;
            UpgradeProgress = 0;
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