using DOL.Database;
using DOL.GS;
using System;

namespace Blackthorn.GS
{
    /// <summary>
    /// A collectible static item that players can interact with to obtain quest items
    /// </summary>
    public class QuestCollectibleItem : GameStaticItem
    {
        public DbItemTemplate CollectibleTemplate { get; set; }
        public int QuestCollectibleType { get; set; } // 1=herbs, 2=ore, 3=artifacts, 4=crystals

        public QuestCollectibleItem()
        {
            Name = "Quest Collectible";
            Level = 1;
            Realm = eRealm.None;
            LoadedFromScript = false; // Make sure it can be saved to database
        }

        public void SetAppearanceFromType()
        {
            switch (QuestCollectibleType)
            {
                case 1: // Herbs
                    Model = 1311;
                    Name = "Medicinal Herbs";
                    break;
                case 2: // Ore
                    Model = 1305;
                    Name = "Mineral Deposit";
                    break;
                case 3: // Artifacts
                    Model = 1308;
                    Name = "Ancient Relic";
                    break;
                case 4: // Crystals
                    Model = 1309;
                    Name = "Energy Crystal";
                    break;
                default:
                    Model = 1311;
                    Name = "Quest Collectible";
                    break;
            }
        }

        public override void SaveIntoDatabase()
        {
            // Use the base GameStaticItem save method which uses DbWorldObject
            base.SaveIntoDatabase();
            
            // After saving, store our custom data in the LootTableName field
            if (InternalID != null)
            {
                var dbObj = GameServer.Database.FindObjectByKey<DbWorldObject>(InternalID);
                if (dbObj != null)
                {
                    // Store collectible data in simple format in the LootTableName field
                    // Format: templateId|collectibleType
                    string collectibleData = $"{CollectibleTemplate?.Id_nb ?? ""}|{QuestCollectibleType}";
                    dbObj.LootTableName = collectibleData;
                    dbObj.ClassType = typeof(QuestCollectibleItem).FullName;
                    GameServer.Database.SaveObject(dbObj);
                }
            } 
        }

        public override void LoadFromDatabase(DataObject obj)
        {
            // Use the base GameStaticItem load method
            base.LoadFromDatabase(obj);
            
            // Load our custom data from the LootTableName field
            DbWorldObject dbObj = obj as DbWorldObject;
            if (dbObj != null && !string.IsNullOrEmpty(dbObj.LootTableName))
            {
                try
                {
                    // Parse the data stored in LootTableName
                    string[] parts = dbObj.LootTableName.Split('|');
                    if (parts.Length >= 2)
                    {
                        // Format: templateId|collectibleType
                        string templateId = parts[0];
                        if (!string.IsNullOrEmpty(templateId))
                        {
                            CollectibleTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>(templateId);
                        }
                        
                        if (int.TryParse(parts[1], out int collectibleType))
                        {
                            QuestCollectibleType = collectibleType;
                            SetAppearanceFromType();
                        }
                    }
                }
                catch (Exception ex)
                {
                    // If parsing fails, use defaults
                    QuestCollectibleType = 1;
                    SetAppearanceFromType();
                }
            }
            else
            {
                // Set defaults if no data found
                QuestCollectibleType = 1;
                SetAppearanceFromType();
            }
        }
    }
} 