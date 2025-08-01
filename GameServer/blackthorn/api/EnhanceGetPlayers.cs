using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/enhance/get-players", "Get players for enhancement", runOnGameLoop: true)]
    public class EnhanceGetPlayers : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            using var reader = new StreamReader(c.Request.Body);
           
            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no auth"
                });
                return;
            }

            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no player found"
                });
                return;
            }
            AbstractCraftingSkill craftSkill = CraftingMgr.getSkillbyEnum(player.CraftingPrimarySkill);

            List<DbInventoryItem> enhancerItems = player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack).Where(a => GlobalConstants.IsArmor(a.Object_Type) || GlobalConstants.IsWeapon(a.Object_Type)).ToList();
            EnhancePlayer enhancer = new EnhancePlayer()
            {
                Name = player.Name,
                Id = player.ObjectId,
                Items = enhancerItems.Select(a => new EnhanceItem(a, player, craftSkill)).ToList()
            };

            List<EnhancePlayer> players = new List<EnhancePlayer>()
            {
                enhancer
            };
            /*
            foreach (var near in player.GetPlayersInRadius(500))
            {
                if (near.Name == player.Name) continue;
                List<DbInventoryItem> nearItems = near.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack).Where(a => GlobalConstants.IsArmor(a.Object_Type) || GlobalConstants.IsWeapon(a.Object_Type)).ToList();
                EnhancePlayer nearByEnhance = new EnhancePlayer()
                {
                    Name = near.Name,
                    Id = near.ObjectId,
                    Items = enhancerItems.Select(a => new EnhanceItem(a, player, craftSkill)).ToList()
                };
                players.Add(nearByEnhance);
            }*/
            string crafterName = EnhancementManager.GetCrafterName(player.CraftingPrimarySkill);
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                players = players,
                crafterName
            });
        }
    }
    public class EnhanceItem : AppInventoryItem
    {
        public bool hasBeenEnhanced
        {
            get;
            set;
        }
        public string enhancementError
        {
            get;set;
        }
        public string crafterName
        {
            get;
            set;
        }
        public string itemCraftName
        {
            get;
            set;
        }
        public PrimaryEnhancement primaryEnhancement
        {
            get;
            set;
        }
        public SecondaryEnhancement secondaryEnhancement
        {
            get;
            set;
        }
        public EnhanceItem(DbInventoryItem item, BTPlayer player, AbstractCraftingSkill craftingSkill) :
            base(item)
        {
            crafterName = EnhancementManager.GetCrafterName(player.CraftingPrimarySkill);
            itemCraftName = EnhancementManager.GetCrafterName(CraftingMgr.GetCraftingSkill(item));
            
            // Check if item has been enhanced by current crafter type
            hasBeenEnhanced = item.Description.Contains($"Upgraded by {crafterName}") || 
                             item.Description.Contains($"Secondary Enhancement by {crafterName}");

            // Get item data for detailed enhancement information
            var itemData = GameServer.Database.FindObjectByKey<DbItemData>(item.Id_nb);
            
            // Set up primary enhancement information
            if (itemData != null && itemData.EnhancementType > 0)
            {
                primaryEnhancement = new PrimaryEnhancement
                {
                    crafterName = EnhancementManager.GetCrafterName((eCraftingSkill)itemData.EnhancementType),
                    enhancedBy = itemData.EnhancedBy,
                    enhancementType = itemData.EnhancementType,
                    completed = itemData.QualityAssessmentCompleted,
                    progress = $"{itemData.QualityAssessmentXP / 100.0:F1}/{QualityAssessmentService.GetPointsNeededForCompletion(item.Level)}"
                };
            }
            
            // Set up secondary enhancement information
            if (itemData != null && itemData.SecondaryEnhancementType > 0)
            {
                secondaryEnhancement = new SecondaryEnhancement
                {
                    crafterName = EnhancementManager.GetCrafterName((eCraftingSkill)itemData.SecondaryEnhancementType),
                    enhancedBy = itemData.SecondaryEnhancedBy,
                    enhancementType = itemData.SecondaryEnhancementType,
                    completed = itemData.SecondaryQualityAssessmentCompleted,
                    progress = $"{itemData.SecondaryQualityAssessmentXP / 100.0:F1}/{QualityAssessmentService.GetPointsNeededForCompletion(item.Level)}"
                };
            }
            else if (itemData != null && itemData.EnhancementType > 0)
            {
                // Item has primary enhancement but no secondary - can be secondary enhanced
                bool isPrimarySkill = player.CraftingPrimarySkill == eCraftingSkill.WeaponCrafting ||
                                     player.CraftingPrimarySkill == eCraftingSkill.ArmorCrafting ||
                                     player.CraftingPrimarySkill == eCraftingSkill.Fletching ||
                                     player.CraftingPrimarySkill == eCraftingSkill.Tailoring;
                                     
                bool isSecondarySkill = player.CraftingPrimarySkill == eCraftingSkill.SpellCrafting ||
                                       player.CraftingPrimarySkill == eCraftingSkill.Alchemy;
                
                if (isSecondarySkill)
                {
                    secondaryEnhancement = new SecondaryEnhancement
                    {
                        crafterName = EnhancementManager.GetCrafterName(player.CraftingPrimarySkill),
                        canEnhance = true
                    };
                }
            }

            eEnhancementError error = craftingSkill.CanEnhanceItem(player, item);
            if (error != eEnhancementError.None)
            {
                enhancementError = error.GetStringValue();
            }
        }
    }
    
    public class PrimaryEnhancement
    {
        public string crafterName { get; set; }
        public string enhancedBy { get; set; }
        public int enhancementType { get; set; }
        public bool completed { get; set; }
        public string progress { get; set; }
    }
    
    public class SecondaryEnhancement
    {
        public string crafterName { get; set; }
        public string enhancedBy { get; set; }
        public int enhancementType { get; set; }
        public bool completed { get; set; }
        public string progress { get; set; }
        public bool canEnhance { get; set; }
    }
    public class EnhancePlayer
    {
        public string Name
        {
            get;
            set;
        }
        public string Id
        {
            get;
            set;
        }
        public List<EnhanceItem> Items { get; set; }
        
    }


}
