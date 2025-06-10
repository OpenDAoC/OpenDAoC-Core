using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Mail;
using System.Reflection;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    public class ZoneItems
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        static Dictionary<string, object> cache = new();
        private readonly PasswordVerification _passwordVerification;
        public async Task Handle(HttpContext c)
        {

            string password = c.Request.RouteValues["password"]?.ToString();

            if (!_passwordVerification.VerifyAPIPassword(password))
            {
                c.Response.StatusCode = 401;
                await c.Response.WriteAsJsonAsync(new { error = "No bread for you!" });
                return;
            }

            using var reader = new StreamReader(c.Request.Body);

            string f = c.Request.Query["password"];
            int realm = int.Parse(c.Request.Query["realm"]);
            if (f != "adfdshui834_dn<")
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                });
                return;
            }
            bool caches = true;


            string cacheKey = $"zi5:realm:{realm}";
            if (cache.ContainsKey(cacheKey) && caches)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    data = cache[cacheKey]
                });
                return;
            }


            var allLootTemplates = GameServer.Database.SelectAllObjects<DbLootTemplate>();
            var allItems = GameServer.Database.SelectAllObjects<DbItemTemplate>() .ToList();
           // eObjectType
            List<GameNPC> allNpcs = new();
            foreach (var region in WorldMgr.GetAllRegions())
            {
                if (region.ID != 1) continue;
                allNpcs.AddRange(WorldMgr.GetNPCsFromRegion(region.ID).ToList());
            }
            foreach (GameNPC npc in allNpcs)
            {

                if (string.IsNullOrEmpty(npc.LootListID))
                {
                    npc.LootListID = npc.Name.ToLower();
                }
            }
            Console.WriteLine($"{allNpcs.Count} npcs");
            Console.WriteLine($"{allItems.Count} allItems");
            Console.WriteLine($"{allLootTemplates.Count} allLootTemplates");

            List<Initial> allInitials = new List<Initial>();
            /*
            foreach (GameNPC npc in npcs)
            {
                if (string.IsNullOrEmpty(npc.LootListID))
                {
                    npc.LootListID = npc.Name.ToLower();
                }
                var templates = allLootTemplates.Where(a => a.TemplateName.ToLower() == npc.LootListID.ToLower());
                var items = templates.Select(a => allItems.Where(b => b.Id_nb == a.ItemTemplateID).FirstOrDefault()).Where(a => a != null).ToList();
                var initials = items.Select(a => new Initial()
                {
                    ZoneId = npc.CurrentZone.ID,
                    ObjectType = a.Object_Type,
                    ItemType = a.Item_Type
                }).ToList();
                //Console.WriteLine($"Got {items.Count} items, {initials.Count} initials");

                allInitials.AddRange(initials);
                foreach (var template in templates)
                {

                }

            }*/


            List<eObjectType> validObjectTypes = new();
            switch (realm)
            {
                case 1:
                    validObjectTypes.AddRange(GeneratedUniqueItem.AlbionWeapons);
                    validObjectTypes.AddRange(GeneratedUniqueItem.AlbionArmor);
                    validObjectTypes.Add(eObjectType.Magical);
                    break;
                case 2:
                    validObjectTypes.AddRange(GeneratedUniqueItem.MidgardWeapons);
                    validObjectTypes.AddRange(GeneratedUniqueItem.MidgardArmor);
                    validObjectTypes.Add(eObjectType.Magical);
                    break;
                case 3:
                    validObjectTypes.AddRange(GeneratedUniqueItem.HiberniaWeapons);
                    validObjectTypes.AddRange(GeneratedUniqueItem.HiberniaArmor);
                    validObjectTypes.Add(eObjectType.Magical);
                    break;
            }
            foreach (DbLootTemplate lootTemplate in allLootTemplates)
            {
                var npcs = allNpcs.Where(a => a.LootListID == lootTemplate.TemplateName).ToList();
                if (npcs.Count == 0) continue;

                var item = allItems.FirstOrDefault(b => b.Id_nb == lootTemplate.ItemTemplateID);
                if (item == null) continue;
                if (!validObjectTypes.Contains((eObjectType)item.Object_Type)) continue;



                /*
                Console.WriteLine($"{item.Level} - {item.Name}");

                foreach (GameNPC npc in npcs)
                {
                    
                }*/
                var initial = new Initial()
                {
                    ZoneId =0,// npc.CurrentZone.ID,
                    ObjectType = item.Object_Type,
                    ItemType = item.Item_Type,
                    Model = item.Model,
                    ItemLevel = item.Level
                };

                allInitials.Add(initial);
                if (allInitials.Count % 2000 == 0)
                {
                    Console.WriteLine($"Now got {allInitials.Count} allInitials");
                }

            }
            Console.WriteLine($"Got {allInitials.Count} initials");


            object cacheit = allInitials.GroupBy(a => new { a.ObjectType, a.ZoneId, a.ItemType }).Select(a =>
            {
                return new
                {
                    count = a.ToList().Count,
                    zoneId = a.Key.ZoneId,
                    objectType = a.Key.ObjectType,
                    itemType = a.Key.ItemType,
                    model = a.FirstOrDefault().Model,
                    levels = a.ToList().Select(a => a.ItemLevel).GroupBy(a => a).ToDictionary(a => a.Key, a => a.ToList().Count)
                };
            }).ToList();
            if (caches && !cache.ContainsKey(cacheKey))
            {
                cache.Add(cacheKey, cacheit);
            }
            await c.Response.WriteAsJsonAsync(new
            {
                data = cacheit
            }); ;
        }
    }
    class Initial
    {

        public int ZoneId
        {
            get;
            set;
        }
        public int ObjectType
        {
            get;
            set;
        }
        public int ItemType
        {
            get;
            set;
        }
        public int Model
        {
            get;
            set;
        }
        public int ItemLevel
        {
            get;
            set;
        }
        public string Key
        {
            get
            {
                return $"ZoneID:{ZoneId}_OT:{ObjectType}_IT:{ItemType}";
            }
        }

    }
}
