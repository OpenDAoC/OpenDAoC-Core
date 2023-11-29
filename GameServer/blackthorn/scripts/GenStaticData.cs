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
using DOL.GS.PacketHandler;
using System.Net.Sockets;
using System.Text.RegularExpressions;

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
            
            List<ItemTemplate> brokenItems = items.Where(a => a.SPD_ABS == 0 && ((a.Object_Type >= 2 && a.Object_Type <= 28) || a.Object_Type == 42)).ToList();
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
                    if (attempts >= 2000)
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
                bool needsFix = brokenItem.Weight <= 0 || brokenItem.Price == 0 || brokenItem.Price == 100 || brokenItem.IsTradable == false;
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

                        GameServer.Database.ExecuteNonQuery($"update itemtemplate set Weight = {gennedItem.Weight}, Price = {gennedItem.Price}, IsTradable = 1 where Id_nb = '{GameServer.Database.Escape(brokenItem.Id_nb)}'");
                        //GameServer.Database.SaveObject(brokenItem);
                        fixeditems += 1;
                        break;
                    }

                    if (attempts % 500 == 0)
                    {
                        Console.WriteLine($"weight/price - Still attempting to fix {brokenItem.Id_nb} after {attempts} attempts fixed {fixeditems}");
                    }

                    if (attempts >= 2000)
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
                    if (attempts >= 5000)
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


        //Focus level issue
        public static void FixBrokenStaffs()
        {

            List<ItemTemplate> items = GameServer.Database.SelectAllObjects<ItemTemplate>().ToList();

            List<ItemTemplate> brokenItems = items.Where(a => a.Object_Type == (int)eObjectType.Staff).ToList();
            Console.WriteLine($"Going through {brokenItems.Count} staffs");


            int fixeditems = 0;
            foreach (ItemTemplate brokenItem in brokenItems)
            {
                for (int i = 0; i < 10; i++)
                {
                    int statType = brokenItem.GetBonusType2(i);

                    bool fix = statType >= 120 && statType <= 144;
                    if (statType == 165)
                    {
                        fix = true;
                    }
                    if (fix)
                    {
                        int amount = brokenItem.GetBonusAmount(i);
                        int max = Math.Min(50, brokenItem.Level);
                        if (amount < max)
                        {
                            Console.WriteLine($"{brokenItem.Name} has {amount} {statType} but needs to be {brokenItem.Level}");

                            GameServer.Database.ExecuteNonQuery($"update itemtemplate set Bonus{(i + 1)} = {max} where Id_nb = '{GameServer.Database.Escape(brokenItem.Id_nb)}'");
                            fixeditems += 1;
                        }
                    }
                }
            }
            Console.WriteLine($"Fixed {fixeditems} focus staffs");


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


            FixBrokenStaffs();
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

            List<object> classData = new List<object>();
            foreach (eCharacterClass classVal in Enum.GetValues(typeof(eCharacterClass)))
            {
                var charClass = ScriptMgr.FindCharacterClass((int)classVal);
                if (charClass == null) continue;
                switch (classVal)
                {
                    case eCharacterClass.Bainshee:
                    case eCharacterClass.Warlock:
                    case eCharacterClass.Vampiir:
                    case eCharacterClass.Valkyrie:
                    case eCharacterClass.Heretic:
                    case eCharacterClass.MaulerAlb:
                    case eCharacterClass.MaulerHib:
                    case eCharacterClass.MaulerMid:
                        continue;
                }
                List<string> raceNames = charClass.EligibleRaces.Select(a => a.ID.ToString()).ToList();
                classData.Add(new
                {
                    name = charClass.Name,
                    id = charClass.ID,
                    specMultiplier = charClass.SpecPointsMultiplier,
                    isBaseClass = !charClass.HasAdvancedFromBaseClass(),
                    primaryStat = charClass.PrimaryStat,
                    secondaryStat = charClass.SecondaryStat,   
                    tertiaryStat = charClass.TertiaryStat,
                    playableRaces = raceNames

                });
            }

            if (System.IO.Directory.Exists("D:\\Projects\\React\\daoc-shard-player-explorer\\data"))
            {
                System.IO.File.WriteAllText($"D:\\Projects\\React\\daoc-shard-player-explorer\\data\\property_data.json", Newtonsoft.Json.JsonConvert.SerializeObject(propertyNames));
                System.IO.File.WriteAllText($"D:\\Projects\\React\\daoc-shard-player-explorer\\data\\ra_data.json", Newtonsoft.Json.JsonConvert.SerializeObject(output));
                System.IO.File.WriteAllText($"D:\\Projects\\React\\daoc-shard-player-explorer\\data\\class_data.json", Newtonsoft.Json.JsonConvert.SerializeObject(classData));
            }
            List<object> salvageOutput = new List<object>();


            Dictionary<string, object> properties = new Dictionary<string, object>();
            var sCalc = new SalvageCalculator();
            List<ItemTemplate> items = GameServer.Database.SelectAllObjects<ItemTemplate>().ToList();
            List<string> done = new List<string>();

            int itemsDone = 0;

            List<string> doneList = new List<string>();


            string clothSquareTrashloot = @"
            484 silver coin
485 brass coin
509 decorated brooch
581 fishing hooks
582 can of bait
592 polished mirror
584 silver key
609 pile of old coins
620 golden earring
621 silver earring
111 amber nugget
117 pearl
117 moonstone
509 decorated brooch
581 fishing hooks
582 can of bait
586 drinking horn
625 rusted animal trap
111 amber
112 heliodor
112 yellow tourmaline
117 moonstone
585 bronze key
118 polished onyx
118 black diamond
118 onyx
118 obsidian
110 blood red ruby
118 polished onyx
509 decorated brooch
583 golden key
110 red spinel
116 purple amethyst
117 rough diamond
118 black opal
113 green emerald
110 zircon
116 kunzite
117 cat eye�s apatite
118 polished onyx
116 violet diamond
110 red diamond
110 blood red ruby
113 green tourmaline
113 choprase
118 black diamond
111 topaz
112 heliodor
118 obsidian
110 rhodolite
615 broken tusk
518 damaged hoof
625 rusted animal trap
625 rusted animal trap
112 heliodor
114 turquoise
115 azurite
118 obsidian
113 kornerupine
116 alexandrite
111 carnelian
119 sphene
609 pile of old coins
115 lapis lazuli
116 purple amethyst
112 yellow tourmaline
112 yellow topaz
118 onyx
117 moonstone
113 jade
113 aventurine
117 pearl
111 peridot
116 alexandrite
111 carnelian
119 sphene
609 pile of old coins
112 yellow tourmaline
115 azurite
111 topaz
113 jade
113 chyroprase
113 malachite
113 aventurine
116 violet diamond
110 red diamond
117 cat eye�s apatite
111 peridot
113 kornerupine
110 rhodolite
116 kunzite
113 chrome diopside
110 zircon
626 chitin leg tip
516 dented carapace
517 thick carapace

            ";
            var spll = clothSquareTrashloot.Split("\n");
            foreach (string ll in spll)
            {
                string line = ll.Trim();
                if (line.Length < 5) continue;
                string numb = Regex.Match(line, @"\d+").Value;
                string itemName = line.Replace(numb + " ", "").Replace("\r", "");

                foreach (var item in items.Where(a => a.Name.ToLower() == itemName))
                {
                    item.Bonus = 4;
                    GameServer.Database.ExecuteNonQuery($"update itemtemplate set `Bonus` = {item.Bonus} where Id_nb = '{item.Id_nb}'");
                    Console.WriteLine($"Item Name '{itemName}'");
                    Console.WriteLine($"Updated {item.Id_nb} to {item.Bonus}");
                }

            }

            string ggg = "";
            /*
            foreach (var item in items.OrderByDescending(a => a.Level))
            {
                if (item.Object_Type >= (int)eObjectType._FirstArmor && item.Object_Type <= (int)eObjectType._LastArmor)
                {
                    if (item.Item_Type != (int)eInventorySlot.HeadArmor) continue;
                    if (item.Realm == 0) continue;
                    if (item.Price == 0) continue;

                    GameInventoryItem inventoryItem = new GameInventoryItem(item);
                    int craftSkill = (int)CraftingMgr.GetSecondaryCraftingSkillToWorkOnItem(inventoryItem);
                    string key = $"{item.Realm}_{item.Level}_{craftSkill}";
                    if (doneList.Contains(key)) continue;


                    var response = sCalc.GetSalvage((eRealm)item.Realm, inventoryItem, null);

                    //ggg += $"b:({item.Level}, {item.Realm}, {response.ID}, {response.Count}),\n";
                    if (item.Level >= 40)
                    {
                        response.Count = (int)(response.Count / 2);
                    }
                    ggg += $"({item.Level}, {item.Realm}, {craftSkill}, \"{response.ID}\", {response.Count}, \"{item.Id_nb}\"),\n";

                    inventoryItem = null;
                    doneList.Add(key);

                }
            }*/

            for (int level = 1; level <= 51; level++)
            {

                for (int objectType = (int)eObjectType._FirstArmor + 1; objectType <= (int)eObjectType._LastArmor; objectType++)
                {
                    for (int realm = 1; realm <= 3; realm++)
                    {
                        GameInventoryItem inventoryItem = new GameInventoryItem();
                        inventoryItem.Object_Type = objectType;
                        inventoryItem.Level = level;
                        inventoryItem.Price = 100;
                        inventoryItem.SalvageYieldID = 0;
                        inventoryItem.Item_Type = (int)eInventorySlot.HeadArmor;
                        inventoryItem.Realm = realm;
                        int craftSkill = (int)CraftingMgr.GetSecondaryCraftingSkillToWorkOnItem(inventoryItem);
                        string key = $"{inventoryItem.Realm}_{inventoryItem.Level}_{craftSkill}";
                        if (doneList.Contains(key)) continue;


                        var response = sCalc.GetSalvage((eRealm)inventoryItem.Realm, inventoryItem, null);
                        response.Count = (int)(response.Count / 2);
                        ggg += $"({inventoryItem.Level}, {inventoryItem.Realm}, {craftSkill}, \"{response.ID}\", {response.Count}, \"{inventoryItem.Id_nb}\"),\n";

                        inventoryItem = null;
                        doneList.Add(key);
                    }

                    for (int realm = 1; realm <= 3; realm++)
                    {
                        GameInventoryItem inventoryItem = new GameInventoryItem();
                        inventoryItem.Object_Type = (int)eObjectType.Staff;
                        inventoryItem.Level = level;
                        inventoryItem.Price = 100;
                        inventoryItem.SalvageYieldID = 0;
                        inventoryItem.Item_Type = (int)eInventorySlot.TwoHandWeapon;
                        inventoryItem.Realm = realm;
                        int craftSkill = (int)CraftingMgr.GetSecondaryCraftingSkillToWorkOnItem(inventoryItem);
                        string key = $"{inventoryItem.Realm}_{inventoryItem.Level}_{craftSkill}";
                        if (doneList.Contains(key)) continue;


                        var response = sCalc.GetSalvage((eRealm)inventoryItem.Realm, inventoryItem, null);

                        response.Count = (int)(response.Count / 2);
                        ggg += $"({inventoryItem.Level}, {inventoryItem.Realm}, {craftSkill}, \"{response.ID}\", {response.Count}, \"staff_{inventoryItem.Id_nb}\"),\n";

                        inventoryItem = null;
                        doneList.Add(key);
                    }
                }
            }
            System.IO.File.WriteAllText($"sssssssss.txt", ggg);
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