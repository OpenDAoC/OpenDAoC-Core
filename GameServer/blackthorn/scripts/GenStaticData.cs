/*
 * 
 * ATLAS Events
 *
 */
using System;
using System.Reflection;
using log4net;
using DOL.Database;
using DOL.Events;
using DOL.GS.ServerProperties;
using System.Collections.Generic;
using System.Linq;
using DOL.GS.RealmAbilities;
using System.Dynamic;
using DOL.GS.SalvageCalc;

namespace DOL.GS.GameEvents
{
    /// <summary>
    /// This class hold the Character Creation Custom Settings
    /// This is the best example on how to change Characters parameters on Creation.
    /// </summary>
    ///
    public static class GenStaticData
    {

        /// <summary>
        /// Declare a logger for this class.
        /// </summary>
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        public static void FixBrokenWeapons() {
            
            List<ItemTemplate> items = GameServer.Database.SelectAllObjects<ItemTemplate>().ToList();

            List<ItemTemplate> brokenItems = items.Where(a => (a.Id_nb.StartsWith("BT_") || a.Id_nb.Contains("dbe_")) && a.SPD_ABS == 0 && a.Object_Type >= 2 && a.Object_Type <= 28).ToList();
            Console.WriteLine($"Fixing {brokenItems.Count} broken weapons");

            List<eCharacterClass> allClasses = new List<eCharacterClass>();
            foreach (eCharacterClass eCharacterClass in Enum.GetValues(typeof(eCharacterClass)))
            {
                allClasses.Add(eCharacterClass);
            }

            //fix spd_abs
            int fixeditems = 0;
            foreach (ItemTemplate brokenItem in brokenItems) {
                int attempts = 0;
                while (true) {
                    attempts += 1;
                    eCharacterClass randomClass = allClasses.OrderBy(A => System.Guid.NewGuid().ToString()).FirstOrDefault();
                    GeneratedUniqueItem gennedItem = AtlasROGManager.GetROG(false, (byte)brokenItem.Level, (eRealm)brokenItem.Realm, randomClass);
                    if (gennedItem.Object_Type == brokenItem.Object_Type && gennedItem.Item_Type == brokenItem.Item_Type && gennedItem.Hand == brokenItem.Hand) {
                        Console.WriteLine($"Fixed {brokenItem.Id_nb} after {attempts} attempts");
                        brokenItem.SPD_ABS = gennedItem.SPD_ABS;
                        brokenItem.Dirty = true;
                        GameServer.Database.ExecuteNonQuery($"update itemtemplate set SPD_ABS = {gennedItem.SPD_ABS} where Id_nb = '{GameServer.Database.Escape(brokenItem.Id_nb)}'");
                        //GameServer.Database.SaveObject(brokenItem);
                        fixeditems += 1;
                        break;
                    }

                    if (attempts % 500 == 0 ){
                        Console.WriteLine($"spd_abs issue Still attempting to fix {brokenItem.Id_nb} after {attempts} attempts fixed {fixeditems}");
                    }
                    if (attempts >= 10000)
                    {
                        Console.WriteLine($"spd_Abs - Can't fix {brokenItem.Id_nb} sad face, too many attempts");
                        break;
                    }
                }
            }


            fixeditems = 0;
            List<ItemTemplate> aiGeneratedItems = items.Where(a => (a.Id_nb.StartsWith("BT_") || a.Id_nb.Contains("dbe_"))).ToList();
            foreach (ItemTemplate brokenItem in aiGeneratedItems)
            {
                if (brokenItem.Realm == 0) continue;
                bool needsFix = brokenItem.Weight <= 0 || brokenItem.Price == 0 || brokenItem.Price == 100;
                if (!needsFix) continue;

                int attempts = 0;
                while (true)
                {
                    attempts += 1;
                    eCharacterClass randomClass = allClasses.OrderBy(A => System.Guid.NewGuid().ToString()).FirstOrDefault();
                    GeneratedUniqueItem gennedItem = AtlasROGManager.GetROG(false, (byte)brokenItem.Level, (eRealm)brokenItem.Realm, randomClass);

                    bool inLevelRange = (int)Math.Abs(gennedItem.Level - brokenItem.Level) <= 4;
                    if (gennedItem.Object_Type == brokenItem.Object_Type && gennedItem.Item_Type == brokenItem.Item_Type && gennedItem.Hand == brokenItem.Hand && gennedItem.Realm == brokenItem.Realm && inLevelRange)
                    {
                        Console.WriteLine($"Updated weight/price of {brokenItem.Id_nb} after {attempts} attempts");

                        GameServer.Database.ExecuteNonQuery($"update itemtemplate set Weight = {gennedItem.Weight}, Price = {gennedItem.Price} where Id_nb = '{GameServer.Database.Escape(brokenItem.Id_nb)}'");
                        //GameServer.Database.SaveObject(brokenItem);
                        fixeditems += 1;
                        break;
                    }

                    if (attempts % 500 == 0)
                    {
                        Console.WriteLine($"weight/price - Still attempting to fix {brokenItem.Id_nb} after {attempts} attempts fixed {fixeditems}");
                    }

                    if (attempts >= 10000)
                    {
                        Console.WriteLine($"weight/price - Can't fix {brokenItem.Id_nb} sad face, too many attempts");
                        break;
                    }
                }
            }

            //now fix all normal items with no weight
            fixeditems = 0;
            foreach (ItemTemplate brokenItem in items)
            {
                if (brokenItem.Realm == 0) continue;
                bool needsFix = brokenItem.Weight <= 0;
                if (!needsFix) continue;

                if (brokenItem.Object_Type == 0) continue;
                if (brokenItem.Object_Type > 38) continue;

                int attempts = 0;
                while (true)
                {
                    attempts += 1;
                    eCharacterClass randomClass = allClasses.OrderBy(A => System.Guid.NewGuid().ToString()).FirstOrDefault();
                    GeneratedUniqueItem gennedItem = AtlasROGManager.GetROG(false, (byte)brokenItem.Level, (eRealm)brokenItem.Realm, randomClass);

                    bool inLevelRange = (int)Math.Abs(gennedItem.Level - brokenItem.Level) <= 4;
                    if (gennedItem.Object_Type == brokenItem.Object_Type && gennedItem.Item_Type == brokenItem.Item_Type && gennedItem.Hand == brokenItem.Hand && gennedItem.Realm == brokenItem.Realm && inLevelRange)
                    {
                        Console.WriteLine($"Updated weight of {brokenItem.Id_nb} after {attempts} attempts");

                        GameServer.Database.ExecuteNonQuery($"update itemtemplate set Weight = {gennedItem.Weight} where Id_nb = '{GameServer.Database.Escape(brokenItem.Id_nb)}'");
                        //GameServer.Database.SaveObject(brokenItem);
                        fixeditems += 1;
                        break;
                    }

                    if (attempts % 500 == 0)
                    {
                        Console.WriteLine($"weight - Still attempting to fix {brokenItem.Id_nb} after {attempts} attempts fixed {fixeditems}");
                    }
                    if (attempts >= 10000)
                    {
                        Console.WriteLine($"weight - Can't fix {brokenItem.Id_nb} ({brokenItem.Object_Type}) sad face, too many attempts");
                        break;
                    }
                }

            }
            Console.WriteLine($"Completed weight/price fixes");
            Console.WriteLine($"Completed weight/price fixes");
            Console.WriteLine($"Completed weight/price fixes");

            List<ItemTemplate> brokenDescriptionItems = items.Where(a => a.Description != null && a.Description.Contains("Generated using")).ToList();

            foreach (ItemTemplate brokenItem in brokenItems)
            {
                 GameServer.Database.ExecuteNonQuery($"update itemtemplate set Description = '' where Id_nb = '{GameServer.Database.Escape(brokenItem.Id_nb)}'");

            }

        }
                /// <summary>
        /// Register Character Creation Events
        /// </summary>
        /// <param name="e"></param>
        /// <param name="sender"></param>
        /// <param name="args"></param>
        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            log.Info("Generating static data");


FixBrokenWeapons();


            List<ClassXRealmAbility> classxra = GameServer.Database.SelectAllObjects<ClassXRealmAbility>().ToList();
            List<DBAbility> abilities = GameServer.Database.SelectAllObjects<DBAbility>().ToList();

            List<object> output = new List<object>();
            foreach (ClassXRealmAbility ra in classxra)
            {
                var ability = abilities.Where(a => a.KeyName == ra.AbilityKey).FirstOrDefault();
                if (ability == null)
                {
                    log.Info($"GenData couldn't find {ra.AbilityKey}");
                    continue;
                }
                var instance = SkillBase.GetNewAbilityInstance(ability) as RealmAbility;
                if (instance == null)
                {
                    log.Info($"{ability.Implementation} not found");
                    continue;
                }
                List<int> values = new List<int>();
                List<int> costs = new List<int>();
                for (int i = 1; i <= instance.MaxLevel; i++)
                {
                    int cost = instance.CostForUpgrade(i - 1);
                    costs.Add(cost);

                    if (instance is RAStatEnhancer)
                    {
                        values.Add(((RAStatEnhancer)instance).GetAmountForLevel(i));
                    }
                    if (instance is RAPropertyEnhancer)
                    {
                        values.Add(((RAPropertyEnhancer)instance).GetAmountForLevel(i));
                    }
                }

                string delve = string.Join("\n", instance.DelveInfo);
                object obj = new
                {
                    name = ability.Name,
                    classId = ra.CharClass,
                    delve = delve,
                    costs = costs,
                    values = values
                };
                output.Add(obj);

            }
            if (System.IO.Directory.Exists("D:\\Projects\\React\\daoc-shard-player-explorer\\data"))
            {
                System.IO.File.WriteAllText($"D:\\Projects\\React\\daoc-shard-player-explorer\\data\\ra_data.json", Newtonsoft.Json.JsonConvert.SerializeObject(output));
            }
            List<object> propertyNames = new List<object>();
            foreach (var kvp in SkillBase.PropertyNames)
            {
                propertyNames.Add(new
                {
                    name = kvp.Key,
                    value = kvp.Value,
                });
            }

            if (System.IO.Directory.Exists("D:\\Projects\\React\\daoc-shard-player-explorer\\data"))
            {
                System.IO.File.WriteAllText($"D:\\Projects\\React\\daoc-shard-player-explorer\\data\\property_data.json", Newtonsoft.Json.JsonConvert.SerializeObject(propertyNames));
            }
            List<object> salvageOutput = new List<object>();


            Dictionary<string, object> properties = new Dictionary<string, object>();
            var sCalc = new SalvageCalculator();
            List<ItemTemplate> items = GameServer.Database.SelectAllObjects<ItemTemplate>().ToList();
            List<string> done = new List<string>();

            int itemsDone = 0;
            /*
            foreach (var item in items.OrderByDescending(a => a.Level))
            {
                //( int ObjectType, int ItemType, int Extension, int Level, int SPD_ABS, int Item_Type, int Type_Damage, int Price, bool IsCrafted)
                string key = $"l{item.Level}r{item.Realm}it{item.Item_Type}e{item.Extension}spd{item.SPD_ABS}td{item.Type_Damage}pr{item.Price}";
                //if (done.Contains(key)) continue;

                SalvageOutput salv = new SalvageOutput()
                {
                    ObjectType = item.Object_Type,
                    ItemType = item.Item_Type,
                    Extension = item.Extension,
                    Level = item.Level,
                    SPD_ABS = item.SPD_ABS,
                    Type_Damage = item.Type_Damage,
                    Price = item.Price,
                    IsCrafted = false
                };

                var response = sCalc.GetSalvage2((eRealm)item.Realm, salv.ObjectType, salv.Extension, salv.Level, salv.SPD_ABS, salv.ItemType, salv.Type_Damage, salv.Price, false);

                string prior = item.GeneratedSalvage;

                item.GeneratedSalvage = Newtonsoft.Json.JsonConvert.SerializeObject(new
                {
                    Count = response.Count,
                    Material = response.ID
                });

                Console.WriteLine($"generated {item.GeneratedSalvage}");
                if (prior != item.GeneratedSalvage)
                {
                    item.Dirty = true;
                    GameServer.Database.ExecuteNonQuery($"update itemtemplate set GeneratedSalvage = '{item.GeneratedSalvage}' where Id_nb = '{item.Id_nb}'");
                    itemsDone += 1;

                    if (itemsDone % 50 == 0)
                    {
                        Console.WriteLine($"Doneee {itemsDone}");
                        
                    }
                }

                salvageOutput.Add(new
                {
                    Key = key,
                    Object_Type = item.Object_Type,
                    ItemType = item.Item_Type,
                    Extension = item.Extension,
                    Level = item.Level,
                    SPD_ABS = item.SPD_ABS,
                    Type_Damage = item.Type_Damage,
                    Price = item.Price,
                    IsCrafted = false
                });
                done.Add(key);
            }*/
            if (System.IO.Directory.Exists("D:\\Projects\\React\\daoc-shard-player-explorer\\data"))
            {
                System.IO.File.WriteAllText($"D:\\Projects\\React\\daoc-shard-player-explorer\\data\\salvage_data.json", Newtonsoft.Json.JsonConvert.SerializeObject(salvageOutput));
            }


            List<MerchantItem> merchantItems = GameServer.Database.SelectAllObjects<MerchantItem>().ToList();
            List<ItemTemplate> allItems = GameServer.Database.SelectAllObjects<ItemTemplate>().ToList();
            /*
            foreach (MerchantItem merchantItem in merchantItems)
            {
                var exists = allItems.Where(a => a.Id_nb == merchantItem.ItemTemplateID).FirstOrDefault();
                if (exists != null) continue;

                Console.WriteLine(" ");
                Console.WriteLine($"Trying to fix merchantitem {merchantItem.ItemListID} - {merchantItem.ItemTemplateID}");

                var matchingItems = allItems.Where(item => item.Id_nb.Substring(0, item.Id_nb.Length - 1) == merchantItem.ItemTemplateID).ToList();
                if (matchingItems.Count == 0)
                {
                    matchingItems = allItems.Where(item => item.Id_nb == merchantItem.ItemTemplateID.Substring(0, merchantItem.ItemTemplateID.Length - 1)).ToList();
                }
                if (matchingItems.Count == 0)
                {
                    Console.WriteLine($"Can't fix it, no matching items");
                    continue;
                }
                if (matchingItems.Count > 1)
                {
                    Console.WriteLine($"Can't fix it, too many matching items {matchingItems.Count}");
                    continue;
                }
                if (matchingItems.Count == 1)
                {
                    Console.WriteLine($"Easy fix!");
                    ItemTemplate item = matchingItems.FirstOrDefault();
                    merchantItem.ItemTemplateID = item.Id_nb;
                    merchantItem.Dirty = true;
                    GameServer.Database.SaveObject(merchantItem);

                }
            }
            */
            
            /*
            List<string> doneKeys = new List<string>();
            foreach (MerchantItem merchantItem in merchantItems.ToList())
            {
                string key = $"{merchantItem.ItemListID}_{merchantItem.ItemTemplateID}_{merchantItem.PageNumber}_{merchantItem.SlotPosition}";
                if (doneKeys.Contains(key))
                {
                    Console.WriteLine($"Already done key {key}");
                    continue;
                }
                var sameSlots = merchantItems.Where(a => a.ItemListID == merchantItem.ItemListID && a.PageNumber == merchantItem.PageNumber && a.SlotPosition == merchantItem.SlotPosition && a.ObjectId != merchantItem.ObjectId).ToList();
                if (sameSlots.Count > 0)
                {
                    Console.WriteLine($"{merchantItem.ObjectId} {merchantItem.ItemListID} has {merchantItem.ItemTemplateID} x{sameSlots.Count}! removing all of them except 1");
                    foreach (var slot in sameSlots)
                    {
                        GameServer.Database.ExecuteNonQuery($"delete from merchantitem where MerchantItem_ID = '{slot.ObjectId}'");
                    }
                }
                doneKeys.Add(key);

            }*/
        }
    }

    class SalvageOutput
    {
        public int ObjectType;
        public int ItemType;
        public int Extension;
        public int Level;
        public int SPD_ABS;
        public int Type_Damage;
        public long Price;
        public bool IsCrafted;
    }

}