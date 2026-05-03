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
    [APIRoute(APIMethod.GET, "/enhance/get-players", "Get players for enhancement")]
    public class EnhanceGetPlayers : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static bool IsPrimaryEnhancementSkill(eCraftingSkill skill)
        {
            return AbstractCraftingSkill.PrimaryEnhancementSkills.Contains(skill);
        }

        public static bool IsSecondaryEnhancementSkill(eCraftingSkill skill)
        {
            return AbstractCraftingSkill.SecondaryEnhancementSkills.Contains(skill);
        }

        private static IEnumerable<DbInventoryItem> GetEnhanceableInventoryItems(GamePlayer player)
        {
            IEnumerable<DbInventoryItem> equippedItems = player.Inventory.EquippedItems;
            IEnumerable<DbInventoryItem> backpackItems = player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

            return equippedItems
                .Concat(backpackItems)
                .Where(item => item != null &&
                    (GlobalConstants.IsArmor(item.Object_Type)
                    || GlobalConstants.IsWeapon(item.Object_Type)
                    || GlobalConstants.IsInstrument(item.Object_Type)))
                .GroupBy(item => item.ObjectId)
                .Select(group => group.First())
                .OrderBy(item => item.SlotPosition);
        }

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

            eCraftingSkill selectedSkill = player.CraftingPrimarySkill;
            if (int.TryParse(c.Request.Query["craftSkillValue"], out int requestedSkillValue)
                && System.Enum.IsDefined(typeof(eCraftingSkill), requestedSkillValue))
            {
                selectedSkill = (eCraftingSkill)requestedSkillValue;
            }

            if (!AbstractCraftingSkill.IsEnhancementSkill(selectedSkill))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "The selected craft skill cannot be used for enhancement"
                });
                return;
            }

            List<DbInventoryItem> enhancerItems = GetEnhanceableInventoryItems(player).ToList();
            EnhancePlayer enhancer = new EnhancePlayer()
            {
                Name = player.Name,
                Id = player.ObjectId,
                Items = enhancerItems.Select(a => new EnhanceItem(a, player, player, selectedSkill)).ToList()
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
                if (near is not BTPlayer nearBtPlayer)
                    continue;

                List<DbInventoryItem> nearItems = GetEnhanceableInventoryItems(nearBtPlayer).ToList();
                EnhancePlayer nearByEnhance = new EnhancePlayer()
                {
                    Name = nearBtPlayer.Name,
                    Id = nearBtPlayer.ObjectId,
                    Items = nearItems.Select(a => new EnhanceItem(a, player, nearBtPlayer, selectedSkill)).ToList()
                };
                players.Add(nearByEnhance);
            }
            string crafterName = EnhancementManager.GetCrafterName(selectedSkill);
            List<EnhancementRequestDto> pendingRequests = EnhancementRequestService.GetPendingForTarget(player)
                .Select(request => new EnhancementRequestDto
                {
                    requestId = request.Id,
                    enhancerName = request.EnhancerPlayer?.Name,
                    itemId = request.ItemId,
                    itemName = request.ItemName,
                    itemSlot = request.ItemSlot,
                    craftSkillValue = request.CraftSkill,
                    secondsRemaining = request.SecondsRemaining
                })
                .ToList();

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                players = players,
                crafterName,
                pendingRequests
            });
        }
    }
    public class EnhanceItem : AppInventoryItem
    {
        private static EnhancementPreviewResponse BuildEnhancementPreview(BTPlayer enhancerPlayer, BTPlayer targetPlayer, DbInventoryItem item, eCraftingSkill craftSkill)
        {
            if (item == null || !AbstractCraftingSkill.IsEnhancementSkill(craftSkill))
                return null;

            AbstractCraftingSkill selectedCraftSkill = CraftingMgr.getSkillbyEnum(craftSkill);
            if (selectedCraftSkill == null)
                return null;

            return selectedCraftSkill.PreviewEnhancement(enhancerPlayer, new GameInventoryItem(item), true, true, targetPlayer);
        }

        private static eCraftingSkill GetPrimaryEnhancementSkill(DbInventoryItem item)
        {
            if (item == null)
                return eCraftingSkill.NoCrafting;

            eCraftingSkill itemCraftSkill = CraftingMgr.GetCraftingSkill(item);
            if (!EnhanceGetPlayers.IsPrimaryEnhancementSkill(itemCraftSkill))
                return eCraftingSkill.NoCrafting;

            if (itemCraftSkill == eCraftingSkill.SpellCrafting || itemCraftSkill == eCraftingSkill.Alchemy)
                return eCraftingSkill.NoCrafting;

            return itemCraftSkill;
        }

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
        public EnhanceItem(DbInventoryItem item, BTPlayer player, BTPlayer targetPlayer, eCraftingSkill selectedSkill):
            base(item)
        {
            if (!EnhanceGetPlayers.IsPrimaryEnhancementSkill(selectedSkill) && !EnhanceGetPlayers.IsSecondaryEnhancementSkill(selectedSkill))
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
            if ((itemData?.EnhancementType ?? 0) == 0)
            {
                eCraftingSkill primarySkill = GetPrimaryEnhancementSkill(item);
                if (primarySkill != eCraftingSkill.NoCrafting)
                    primaryEnhancementPreview = BuildEnhancementPreview(player, targetPlayer, item, primarySkill);
            }

            secondaryEnhancementSpellcraftPreview = BuildEnhancementPreview(player, targetPlayer, item, eCraftingSkill.SpellCrafting);
            secondaryEnhancementAlchemyPreview = BuildEnhancementPreview(player, targetPlayer, item, eCraftingSkill.Alchemy);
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

    public class EnhancementRequestDto
    {
        public string requestId { get; set; }
        public string enhancerName { get; set; }
        public string itemId { get; set; }
        public string itemName { get; set; }
        public int itemSlot { get; set; }
        public eCraftingSkill craftSkillValue { get; set; }
        public int secondsRemaining { get; set; }
    }


}
