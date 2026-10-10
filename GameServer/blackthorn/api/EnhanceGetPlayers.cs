using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/enhance/get-players", "Get players for enhancement")]
    public class EnhanceGetPlayers : InGameRouteHandler
    {
        public static bool IsBaseEnhancementSkill(eCraftingSkill skill)
        {
            return skill == eCraftingSkill.ArmorCrafting
                || skill == eCraftingSkill.Fletching
                || skill == eCraftingSkill.Tailoring
                || skill == eCraftingSkill.WeaponCrafting;
        }

        public static bool IsSpecialEnhancementSkill(eCraftingSkill skill)
        {
            return skill == eCraftingSkill.Alchemy || skill == eCraftingSkill.SpellCrafting;
        }

        public static bool UsesDarknessFallsSeals(DbInventoryItem item)
        {
            return DarknessFallsMerchantDropService.IsRecoveredDrop(item);
        }

        private static IEnumerable<DbInventoryItem> GetEnhanceableInventoryItems(GamePlayer player)
        {
            IEnumerable<DbInventoryItem> equippedItems = player.Inventory.EquippedItems;
            IEnumerable<DbInventoryItem> backpackItems = player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

            return equippedItems
                .Concat(backpackItems)
                .Where(AbstractCraftingSkill.IsEnhanceableItemType)
                .GroupBy(item => item.ObjectId)
                .Select(group => group.First())
                .OrderBy(item => item.SlotPosition);
        }

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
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
            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            // Built on the game loop because it walks live world structures: the nearby-player scan
            // enumerates the subzone lists that the game loop mutates every tick, and the previews
            // read live inventory/crafting state. Doing this off-thread races those mutations.
            GameLoopService.Instance.Post(static state =>
            {
                var (player, selectedSkill, completionSource) = state;

                try
                {
                    completionSource.SetResult(BuildResponse(player, selectedSkill));
                }
                catch (System.Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (player, selectedSkill, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }

        private static object BuildResponse(BTPlayer player, eCraftingSkill selectedSkill)
        {
            EnhancePlayer enhancer = new EnhancePlayer()
            {
                Name = player.Name,
                Id = player.ObjectId,
                Items = GetEnhanceableInventoryItems(player)
                    .Select(item => new EnhanceItem(item, player, player, selectedSkill))
                    .ToList()
            };

            List<EnhancePlayer> players = new List<EnhancePlayer>()
            {
                enhancer
            };

            List<GamePlayer> nearbyPlayers = player.GetPlayersInRadius(350);
            if (nearbyPlayers.Count >= 10)
            {
                return new
                {
                    success = false,
                    error = "Too many players nearby, move to somewhere with less players"
                };
            }

            foreach (GamePlayer near in nearbyPlayers)
            {
                if (near.Name == player.Name)
                    continue;
                if (near is not BTPlayer nearBtPlayer)
                    continue;
                if (!CharacterModeRules.CanInteract(player, nearBtPlayer, true))
                    continue;

                players.Add(new EnhancePlayer()
                {
                    Name = nearBtPlayer.Name,
                    Id = nearBtPlayer.ObjectId,
                    Items = GetEnhanceableInventoryItems(nearBtPlayer)
                        .Select(item => new EnhanceItem(item, player, nearBtPlayer, selectedSkill))
                        .ToList()
                });
            }

            string crafterName = AbstractCraftingSkill.IsEnhancementSkill(selectedSkill)
                ? EnhancementManager.GetCrafterName(selectedSkill)
                : string.Empty;
            List<EnhancementRequestDto> pendingRequests = EnhancementRequestDto.ForTarget(player);
            List<EnhancementRequestDto> outgoingRequests = EnhancementRequestDto.ForEnhancer(player);

            return new
            {
                success = true,
                players = players,
                crafterName,
                pendingRequests,
                outgoingRequests
            };
        }
    }
    public class EnhanceItem : AppInventoryItem
    {
        private static EnhancementPreviewResponse BuildEnhancementPreview(BTPlayer enhancerPlayer, BTPlayer targetPlayer, DbInventoryItem item, eCraftingSkill craftSkill, bool useDarknessFallsSeals)
        {
            if (item == null || !AbstractCraftingSkill.IsEnhancementSkill(craftSkill))
                return null;
            if (!CharacterModeRules.CanInteract(enhancerPlayer, targetPlayer, true))
                return null;

            AbstractCraftingSkill selectedCraftSkill = CraftingMgr.getSkillbyEnum(craftSkill);
            if (selectedCraftSkill == null)
                return null;

            return selectedCraftSkill.PreviewEnhancement(enhancerPlayer, new GameInventoryItem(item), true, true, targetPlayer, useDarknessFallsSeals);
        }

        private static EnhancementPreviewResponse BuildDarknessFallsSealPreview(BTPlayer enhancerPlayer, DbInventoryItem item, eCraftingSkill craftSkill)
        {
            if (item == null || !AbstractCraftingSkill.IsEnhancementSkill(craftSkill))
                return null;

            var response = new EnhancementPreviewResponse
            {
                Skill = craftSkill,
                CrafterName = EnhancementManager.GetCrafterName(craftSkill),
                Preview = new EnhancementPreview
                {
                    EnhancerSkillPointsOnCompletion = QualityAssessmentService.GetEnhancerSkillPointsOnCompletion(enhancerPlayer, new GameInventoryItem(item), craftSkill),
                    CrafterSkillPointsOnCompletion = QualityAssessmentService.GetCrafterSkillPointsOnCompletion(enhancerPlayer, new GameInventoryItem(item), craftSkill),
                    Points = QualityAssessmentService.GetItemThresholds(QualityAssessmentService.GetOriginalItemLevel(item)).levelAndQuality
                },
                EnhancementMobsRequired = 0
            };

            if (!DarknessFallsSealEnhancementService.TryGetSealCost(item, out string sealId, out int sealCost, out string sealError))
            {
                response.Error = sealError;
                return response;
            }

            int sealCount = DarknessFallsSealEnhancementService.CountSeals(enhancerPlayer, sealId);

            response.DarknessFallsSealEnhancement = true;
            response.CompletedMasterpieceBonus = DarknessFallsSealEnhancementService.CanApplyToCompletedMasterpiece(item);
            response.RewardMultiplier = 2;
            response.SealCostId = sealId;
            response.SealCostName = DarknessFallsSealEnhancementService.GetSealDisplayName(sealId);
            response.SealCostCount = sealCost;
            response.SealCount = sealCount;

            if (!DarknessFallsSealEnhancementService.IsAvailable(enhancerPlayer, item, craftSkill, out string availabilityError))
                response.Error = availabilityError;

            return response;
        }

        private static eCraftingSkill GetBaseEnhancementSkill(DbInventoryItem item)
        {
            if (item == null)
                return eCraftingSkill.NoCrafting;

            eCraftingSkill itemCraftSkill = CraftingMgr.GetCraftingSkill(item);
            if (!EnhanceGetPlayers.IsBaseEnhancementSkill(itemCraftSkill))
                return eCraftingSkill.NoCrafting;

            if (itemCraftSkill == eCraftingSkill.SpellCrafting || itemCraftSkill == eCraftingSkill.Alchemy)
                return eCraftingSkill.NoCrafting;

            return itemCraftSkill;
        }

        private static bool ShouldBuildBaseMaterialPreview(DbInventoryItem item)
        {
            if (item?.ItemData?.BaseEnhancementType > 0)
                return false;

            return GetBaseEnhancementSkill(item) != eCraftingSkill.NoCrafting;
        }

        private static bool ShouldBuildSpecialMaterialPreview(DbItemData itemData)
        {
            return !QualityAssessmentService.HasSpecialEffectEnhancement(itemData);
        }

        public EnhancementPreviewResponse baseEnhancementPreview
        {
            get;set;
        }
        public EnhancementPreviewResponse spellcraftEnhancementPreview
        {
            get; set;
        }
        public EnhancementPreviewResponse alchemyEnhancementPreview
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
        public EnhancementData baseEnhancement
        {
            get;
            set;
        }
        public EnhancementData alchemyEnhancement
        {
            get;
            set;
        }
        public EnhancementData spellcraftEnhancement
        {
            get;
            set;
        }
        public EnhanceItem(DbInventoryItem item, BTPlayer player, BTPlayer targetPlayer, eCraftingSkill selectedSkill):
            base(item)
        {
            var itemData = item.ItemData;
            
            if (itemData != null && itemData.BaseEnhancementType > 0)
            {
                baseEnhancement = BuildEnhancementData(item, itemData, (eCraftingSkill)itemData.BaseEnhancementType, itemData.EnhancedBy);
            }

            if (itemData?.HasAlchemyEnhancement == true)
            {
                alchemyEnhancement = BuildEnhancementData(item, itemData, eCraftingSkill.Alchemy, itemData.AlchemyEnhancedBy);
            }

            if (itemData?.HasSpellcraftEnhancement == true)
            {
                spellcraftEnhancement = BuildEnhancementData(item, itemData, eCraftingSkill.SpellCrafting, itemData.SpellcraftEnhancedBy);
            }

            bool useDarknessFallsSeals = EnhanceGetPlayers.UsesDarknessFallsSeals(item);
            bool hasAnyEnhancement = QualityAssessmentService.HasAnyEnhancement(itemData);

            if (!useDarknessFallsSeals || !hasAnyEnhancement)
            {
                if (ShouldBuildBaseMaterialPreview(item))
                {
                    eCraftingSkill baseSkill = GetBaseEnhancementSkill(item);
                    baseEnhancementPreview = BuildEnhancementPreview(player, targetPlayer, item, baseSkill, useDarknessFallsSeals);
                }

                if (ShouldBuildSpecialMaterialPreview(itemData))
                {
                    spellcraftEnhancementPreview = BuildEnhancementPreview(player, targetPlayer, item, eCraftingSkill.SpellCrafting, useDarknessFallsSeals);
                    alchemyEnhancementPreview = BuildEnhancementPreview(player, targetPlayer, item, eCraftingSkill.Alchemy, useDarknessFallsSeals);
                }
            }
            else if (useDarknessFallsSeals && DarknessFallsSealEnhancementService.CanApplySealRewards(item))
            {
                eCraftingSkill completedSkill = itemData?.BaseEnhancementType > 0
                    ? (eCraftingSkill)itemData.BaseEnhancementType
                    : selectedSkill;

                if (completedSkill == eCraftingSkill.Alchemy)
                    alchemyEnhancementPreview = BuildDarknessFallsSealPreview(player, item, completedSkill);
                else if (completedSkill == eCraftingSkill.SpellCrafting)
                    spellcraftEnhancementPreview = BuildDarknessFallsSealPreview(player, item, completedSkill);
                else
                    baseEnhancementPreview = BuildDarknessFallsSealPreview(player, item, completedSkill);
            }
        }

        private static EnhancementData BuildEnhancementData(DbInventoryItem item, DbItemData itemData, eCraftingSkill skill, string enhancedBy)
        {
            return new EnhancementData
            {
                crafterName = EnhancementManager.GetCrafterName(skill),
                enhancedBy = enhancedBy,
                enhancementType = (int)skill,
                completed = QualityAssessmentService.IsSharedQualityAssessmentCompleted(itemData),
                progress = $"{QualityAssessmentService.GetSharedQualityAssessmentXP(itemData) / 100.0:F1}/{QualityAssessmentService.GetPointsNeededForCompletion(item.Level)}"
            };
        }
    }
    
    public class EnhancementData
    {
        public string crafterName { get; set; }
        public string enhancedBy { get; set; }
        public int enhancementType { get; set; }
        public bool completed { get; set; }
        public string progress { get; set; }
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
        public string targetName { get; set; }
        public int secondsRemaining { get; set; }

        public static List<EnhancementRequestDto> ForTarget(BTPlayer player)
        {
            return EnhancementRequestService.GetPendingForTarget(player).Select(From).ToList();
        }

        public static List<EnhancementRequestDto> ForEnhancer(BTPlayer player)
        {
            return EnhancementRequestService.GetPendingForEnhancer(player).Select(From).ToList();
        }

        private static EnhancementRequestDto From(EnhancementRequest request)
        {
            return new EnhancementRequestDto
            {
                requestId = request.Id,
                enhancerName = request.EnhancerPlayer?.Name,
                targetName = request.TargetPlayer?.Name,
                itemId = request.ItemId,
                itemName = request.ItemName,
                itemSlot = request.ItemSlot,
                craftSkillValue = request.CraftSkill,
                secondsRemaining = request.SecondsRemaining
            };
        }
    }


}
