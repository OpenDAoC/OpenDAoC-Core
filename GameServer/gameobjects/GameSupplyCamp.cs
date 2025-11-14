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
                player.Out.SendMessage("You can capture this camp!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                // Future: Implement capture (Phase 7)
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
    }
}