using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;

namespace DOL.Tests.Unit.Gameserver
{
    public class FakePacketLib : PacketLib1124
    {
        public FakePacketLib() : base(null) { }

        public override void SendTradeWindow()
        {
        }
        public override void SendUpdateCraftingSkills()
        {
        }
        public override bool SendCheckLos(GameObject source, GameObject target, CheckLosResponse callback) { return false; }
        public override void SendMessage(string msg, eChatType type, eChatLoc loc) { }
        public override void SendUpdateIcons(System.Collections.IList changedEffects, ref int lastUpdateEffectsCount) { }
        public override void SendConcentrationList() { }
        public override void SendCharStatsUpdate() { }
        public override void SendUpdateWeaponAndArmorStats() { }
        public override void SendUpdateMaxSpeed() { }
        public override void SendEncumbrance() { }
        public override void SendStatusUpdate() { }

        public override void SendCharResistsUpdate()
        {
        }
        public override void SendUpdatePlayer()
        {
           
        }
        public override void SendInventorySlotsUpdate(ICollection<eInventorySlot> slots)
        {
        }
        public override void SendInventoryItemsUpdate(eInventoryWindowType windowType, ICollection<DbInventoryItem> itemsToUpdate)
        {
        }
        public override void SendInventoryItemsUpdate(IDictionary<int, DbInventoryItem> updateItems, eInventoryWindowType windowType)
        {
        }
        public override void SendUpdatePoints()
        {
        }
    }

    public class FakeRegion : Region
    {
        public long FakeElapsedTime;

        public FakeRegion() : base(new RegionData()) { }

        public override ushort ID => 0;
    }

    public class FakeServer : GameServer
    {
        private IObjectDatabase database = new FakeDatabase();

        // Static initializer to set up the log field before any instance is created
        static FakeServer()
        {
            // Initialize the log field using reflection
            try
            {
                // Get the log field from the GameServer class
                var logField = typeof(GameServer).GetField("log", 
                    System.Reflection.BindingFlags.NonPublic | 
                    System.Reflection.BindingFlags.Static);
                
                if (logField != null && logField.GetValue(null) == null)
                {
                    // Create a logger and set it to the log field
                    var logger = DOL.Logging.LoggerManager.Create(typeof(GameServer));
                    logField.SetValue(null, logger);
                    Console.WriteLine("Successfully initialized GameServer log field");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error initializing GameServer log field: {ex.Message}");
            }
        }

        // Constructor that properly initializes the configuration
        public FakeServer() : base(CreateTestConfiguration()) { }

        // Create a minimal test configuration
        private static GameServerConfiguration CreateTestConfiguration()
        {
            var config = new GameServerConfiguration();
            // Set minimal required properties
            config.GMActionsLoggerName = "GMActions";
            config.CheatLoggerName = "Cheats";
            config.DualIPLoggerName = "DualIP";
            config.InventoryLoggerName = "Inventory";
            config.RootDirectory = Directory.GetCurrentDirectory();
            return config;
        }

        protected override IObjectDatabase DataBaseImpl => database;
        protected override void CheckAndInitDB() { }
        public void SetDatabase(IObjectDatabase database) { this.database = database; }

        public static void Load()
        {
            try
            {
                LoadTestDouble(new FakeServer());
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error loading FakeServer: {ex.Message}");
                Console.WriteLine(ex.StackTrace);
            }
        }
    }

    public class FakeDatabase : IObjectDatabase
    {
        public IList<DataObject> SelectObjectReturns { get; set; } = new List<DataObject>();

        public bool AddObject(IEnumerable<DataObject> dataObjects) => throw new NotImplementedException();
        public bool DeleteObject(DataObject dataObject) => throw new NotImplementedException();
        public bool DeleteObject(IEnumerable<DataObject> dataObjects) => throw new NotImplementedException();
        public string Escape(string rawInput) => throw new NotImplementedException();
        public bool ExecuteNonQuery(string rawQuery) => throw new NotImplementedException();
        public void FillObjectRelations(DataObject dataObject) => throw new NotImplementedException();
        public void FillObjectRelations(IEnumerable<DataObject> dataObjects) => throw new NotImplementedException();
        public TObject FindObjectByKey<TObject>(object key) where TObject : DataObject => throw new NotImplementedException();
        public IList<TObject> FindObjectsByKey<TObject>(IEnumerable<object> keys) where TObject : DataObject => throw new NotImplementedException();
        public int GetObjectCount<TObject>() where TObject : DataObject => throw new NotImplementedException();
        public int GetObjectCount<TObject>(string whereExpression) where TObject : DataObject => throw new NotImplementedException();
        public void RegisterDataObject(Type dataObjectType) => throw new NotImplementedException();
        public bool SaveObject(DataObject dataObject) => true;
        public bool SaveObject(IEnumerable<DataObject> dataObjects) => throw new NotImplementedException();
        public IList<TObject> SelectAllObjects<TObject>() where TObject : DataObject => new List<TObject>();

        public TObject SelectObject<TObject>(WhereClause whereClause) where TObject : DataObject => (TObject)SelectObjectReturns.FirstOrDefault();
        public IList<IList<TObject>> MultipleSelectObjects<TObject>(IEnumerable<WhereClause> whereClauseBatch) where TObject : DataObject => throw new NotImplementedException();

        public bool UpdateInCache<TObject>(object key) where TObject : DataObject => false;
        public bool UpdateObjsInCache<TObject>(IEnumerable<object> keys) where TObject : DataObject => throw new NotImplementedException();

        public TObject FindObjectByKey<TObject>(object key) where TObject : DataObject
        {
            return null;
        }

        public bool AddObject(DataObject dataObject)
        {
            return true;
        }

        public IList<TObject> SelectObjects<TObject>(WhereClause whereClause) where TObject : DataObject
        {
            return new List<TObject>();
        }

        public List<TObject> SelectObjectsRaw<TObject>(string rawWhere) where TObject : DataObject
        {
            return new List<TObject>();
        }
    }
}
