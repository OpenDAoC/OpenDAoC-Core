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

            List<DbInventoryItem> enhancerItems = player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack).Where(a => GlobalConstants.IsArmor(a.Object_Type) || GlobalConstants.IsWeapon(a.Object_Type)).ToList();
            EnhancePlayer enhancer = new EnhancePlayer()
            {
                Name = player.Name,
                Id = player.ObjectId,
                Items = enhancerItems.Select(a => new EnhanceItem(a, player)).ToList()
            };

            List<EnhancePlayer> players = new List<EnhancePlayer>()
            {
                enhancer
            };

            var nearbyPlayers = player.GetPlayersInRadius(250).ToList();
            if (nearbyPlayers.ToList().Count >= 10)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = $"Too many players nearby, move to somewhere with less players"
                });
                return;
            }
            foreach (var near in nearbyPlayers)
            {
                if (near.Name == player.Name) continue;
                List<DbInventoryItem> nearItems = near.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack).Where(a => GlobalConstants.IsArmor(a.Object_Type) || GlobalConstants.IsWeapon(a.Object_Type)).ToList();
                EnhancePlayer nearByEnhance = new EnhancePlayer()
                {
                    Name = near.Name,
                    Id = near.ObjectId,
                    Items = nearItems.Select(a => new EnhanceItem(a, player)).ToList()
                };
                players.Add(nearByEnhance);
            }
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
        public EnhancementPreviewResponse primaryEnhancementPreview
        {
            get;set;
        }
        public EnhancementPreviewResponse secondaryEnhancementSpellcraftPreview
        {
            get; set;
        }
        public EnhancementPreviewResponse secondaryEnhancementAlchemyPreview
        {
            get; set;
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
        public EnhanceItem(DbInventoryItem item, BTPlayer player):
            base(item)
        {
            eCraftingSkill primaryCraftSkillVal = CraftingMgr.GetCraftingSkill(item);
            if (primaryCraftSkillVal == eCraftingSkill.NoCrafting)
                return;

            AbstractCraftingSkill primaryCraftSkill = CraftingMgr.getSkillbyEnum(primaryCraftSkillVal);
            if (primaryCraftSkill == null)
                return;
              
            // Get item data for detailed enhancement information
            var itemData = item.ItemData;
            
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
            } else
            {
                primaryEnhancementPreview = primaryCraftSkill.PreviewEnhancement(player, new GameInventoryItem(item), true, true);
            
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
            else
            {
                AbstractCraftingSkill spellCraft = CraftingMgr.getSkillbyEnum(eCraftingSkill.SpellCrafting);
                AbstractCraftingSkill alchemy = CraftingMgr.getSkillbyEnum(eCraftingSkill.Alchemy);
                 
                secondaryEnhancementSpellcraftPreview = spellCraft.PreviewEnhancement(player, new GameInventoryItem(item), true, true);
                secondaryEnhancementAlchemyPreview = alchemy.PreviewEnhancement(player, new GameInventoryItem(item), true, true); 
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
