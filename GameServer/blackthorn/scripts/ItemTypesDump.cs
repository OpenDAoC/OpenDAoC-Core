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
using System.Threading.Tasks;
using DOL.GS.Scripts;
using Newtonsoft.Json;

namespace DOL.GS.GameEvents
{

    class ItemCategoryDump
    {
        public string name
        {
            get;
            set;
        }
        public List<ObjectTypeDump> objectTypeDumps
        {
            get;
            set;
        }
    }
    class ObjectTypeDump
    {
        public string name
        {
            get;
            set;
        }
        public int objectType
        {
            get;
            set;
        }
        public List<ItemTypeDump> itemTypes
        {
            get;
            set;
        }
    }
    class ItemTypeDump
    {
        public string name
        {
            get;
            set;
        }
        public int itemType
        {
            get;
            set;
        }
    }
    public static class ItemTypesDump
    {

        /// <summary>
        /// Declare a logger for this class.
        /// </summary>
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static async Task Detect()
        {
            return;
            log.Info($"[ItemTypesDump] loading..");
            List<eCharacterClass> allClasses = new List<eCharacterClass>();
            foreach (eCharacterClass eCharacterClass in Enum.GetValues(typeof(eCharacterClass)))
            {
                allClasses.Add(eCharacterClass);
            }


            Dictionary<int, List<ItemCategoryDump>> dict = new Dictionary<int, List<ItemCategoryDump>>();
            for (int realm = 1; realm <= 3; realm++)
            {
                dict.Add(realm, new List<ItemCategoryDump>()
                {
                    new ItemCategoryDump()
                    {
                        name = "Armor",
                        objectTypeDumps = new List<ObjectTypeDump>(),
                    },
                    new ItemCategoryDump()
                    {
                        name = "Weapons",
                        objectTypeDumps = new List<ObjectTypeDump>(),
                    },
                    new ItemCategoryDump()
                    {
                        name = "Jewelry",
                        objectTypeDumps = new List<ObjectTypeDump>(),
                    },
                });

                for (int attempt = 0; attempt < 100000; attempt++)
                {
                   
                    eCharacterClass randomClass = allClasses.OrderBy(A => System.Guid.NewGuid().ToString()).FirstOrDefault();
                    GeneratedUniqueItem gennedItem = AtlasROGManager.GetROG(false, (byte)50, (eRealm)realm, randomClass);

                    string tt = gennedItem.Object_Type + "-" + gennedItem.Item_Type;

                    ItemCategoryDump category = null;
                    if (GlobalConstants.IsArmor(gennedItem.Object_Type))
                    {
                        category = dict[realm].Where(a => a.name == "Armor").FirstOrDefault();
                    } else if (GlobalConstants.IsWeapon(gennedItem.Object_Type))
                    {
                        category = dict[realm].Where(a => a.name == "Weapons").FirstOrDefault();
                    } else
                    {
                        category = dict[realm].Where(a => a.name == "Jewelry").FirstOrDefault();
                    }
                    if (category == null)
                    {
                        Console.WriteLine($"We don't support this {gennedItem.Object_Type}");
                    }

                    ObjectTypeDump exists = category.objectTypeDumps.Where(A => A.objectType == gennedItem.Object_Type).FirstOrDefault();
                    if (exists == null)
                    {
                        string name = GlobalConstants.ObjectTypeToName(gennedItem.Object_Type).Replace(" (weapon)", "").Replace(" (armor)", "").Replace(" (item)", "").Replace(" (Item)", "");
                        name = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(name);
                        name = name.Replace("Studded Leather", "Studded");
                        exists = new ObjectTypeDump()
                        {
                            itemTypes = new List<ItemTypeDump>(),
                            name = name,
                            objectType = gennedItem.Object_Type
                        };
                        category.objectTypeDumps.Add(exists);
                    }
                    if (!exists.itemTypes.Exists(b => b.itemType == gennedItem.Item_Type))
                    {
                        string itemTypeName = GeneratedUniqueItem.ArmorSlotToName((eInventorySlot)gennedItem.Item_Type, (eObjectType)gennedItem.Object_Type);
                        if (!GlobalConstants.IsArmor(gennedItem.Object_Type))
                        {
                            itemTypeName = "";
                        }
                        if (!string.IsNullOrEmpty(itemTypeName))
                        {
                            exists.itemTypes.Add(new ItemTypeDump()
                            {
                                itemType = gennedItem.Item_Type,
                                name = itemTypeName
                            });
                        }
                    }
                    
                }
                foreach (var category in dict[realm].ToList())
                {
                    foreach (var objectType in category.objectTypeDumps)
                    {
                        objectType.itemTypes = objectType.itemTypes.OrderBy(a => a.name).ToList();
                    }
                }
                dict[realm] = dict[realm].OrderBy(a => a.name).ToList();
            }
            System.IO.File.WriteAllText("itemtypes.json", JsonConvert.SerializeObject(dict));
            if (System.IO.File.Exists("D:\\Projects\\tauri\\bt-launcher\\src"))
            {
                System.IO.File.WriteAllText("D:\\Projects\\tauri\\bt-launcher\\src\\data\\itemtypes.json", JsonConvert.SerializeObject(dict));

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
            log.Info("CraftDetectoooooor");
            await Detect();


        }
    }
}