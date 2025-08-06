using DOL.Database;
using DOL.GS;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class QuestStepGen_CraftItem : QuestStepGen
    {
        public GameNPC MerchantNPC { get; set; }
        public DbItemTemplate RequiredItem { get; set; }
        public eCraftingSkill RequiredCraftingSkill { get; set; }

        public QuestStepGen_CraftItem(QuestGen questGen) : base(questGen)
        {
        }

        public override DBRewardQuestStep Generate(List<QuestStepGen> currentSteps, List<GameNPC> potentialStepEnemies, GameNPC questGiver, bool ignoreGlobalCheck = false)
        {
            this.ActionType = EPlayerAction.GiveItemToNPC;
            Debug($"CraftItem step starting generation");

            // Use the questGiver as the merchant NPC
            MerchantNPC = questGiver;
            
            // Get missing items from the merchant
            var missingItems = BlackthornUtils.GetMissingItemsFromMerchant(MerchantNPC);
            
            if (missingItems == null || missingItems.Count == 0)
            {
                Debug($"No missing items found for merchant {MerchantNPC.Name}");
                return null;
            }

            // Filter items by level range and craftable types
            var suitableItems = missingItems.Where(item => 
                item.Level >= QuestGen.LevelRange.Min && 
                item.Level <= QuestGen.LevelRange.Max &&
                IsCraftableItem(item)
            ).ToList();

            if (suitableItems.Count == 0)
            {
                Debug($"No suitable craftable items found for merchant {MerchantNPC.Name} in level range {QuestGen.LevelRange.Min}-{QuestGen.LevelRange.Max}");
                return null;
            }

            // Pick a random suitable item and get its crafting skill
            RequiredItem = suitableItems[Util.Random(0, suitableItems.Count - 1)];
            RequiredCraftingSkill = GetCraftingSkillForItem(RequiredItem);
            
            if (RequiredCraftingSkill == eCraftingSkill.NoCrafting)
            {
                Debug($"Item {RequiredItem.Name} ({RequiredItem.Id_nb}) has no crafting skill defined, skipping");
                return null;
            }

            Debug($"Selected item {RequiredItem.Name} for merchant {MerchantNPC.Name} (requires {RequiredCraftingSkill})");

            DbZone merchantZone = QuestGen.GetZone(MerchantNPC.CurrentRegionID, MerchantNPC.X, MerchantNPC.Y);
            if (merchantZone == null)
            {
                Error($"Can't find zone for merchant NPC {MerchantNPC.CurrentRegionID}");
                return null;
            }

            Zone merchantGameZone = WorldMgr.Zones.Values.FirstOrDefault(a => a.ID == merchantZone.ZoneID);
            if (merchantGameZone == null)
            {
                Error($"Can't find game zone for merchant NPC {MerchantNPC.CurrentRegionID}");
                return null;
            }

            if (merchantGameZone.IsRvR)
            {
                Debug($"Merchant NPC is in RvR zone, skipping");
                return null;
            }

            // Create engaging quest description with crafting skill information
            string craftingSkillName = GetCraftingSkillDisplayName(RequiredCraftingSkill);
            var descriptions = new[]
            {
                $"I'm running low on {RequiredItem.Name}. If you have {craftingSkillName} skills, could you craft one and bring it to me? I'll make it worth your while!",
                $"A customer has been asking for {RequiredItem.Name}, but I'm all out! If you could use your {craftingSkillName} skills to craft one and deliver it to me, I'd be grateful.",
                $"My supply of {RequiredItem.Name} has been completely depleted. I need someone with {craftingSkillName} skills to craft one and bring it to me urgently!",
                $"I've sold out of {RequiredItem.Name} and have customers waiting. Could you use your {craftingSkillName} expertise to craft one and deliver it to me?",
                $"There's high demand for {RequiredItem.Name} right now, but I'm out of stock. Please use your {craftingSkillName} skills to craft one and bring it to me!"
            };

            string description = descriptions[new Random().Next(descriptions.Length)];
            this.ExpMult = 2.0; // Crafting quests give good experience

            int xOffset = MerchantNPC.X - (merchantZone.OffsetX * 8192);
            int yOffset = MerchantNPC.Y - (merchantZone.OffsetY * 8192);
            int zoneID = merchantZone.ZoneID;

            DBStep = new DBRewardQuestStep()
            {
                Description = description,
                XOffset = xOffset,
                YOffset = yOffset,
                ZoneID = zoneID,
                Dirty = true,
                RepeatNo = 1 // Only need to craft 1 item
            };

            // Create trigger that fires when the player gives the required item to the merchant NPC
            this.DBTriggerXResults.Add(new DBTriggerXResults()
            {
                Trigger = new DBTrigger()
                {
                    OwnerType = $"quest_step",
                    OwnerID = "",
                    Type = this.ActionType.GetStringValue(),
                    CustomActionPredicate = $"args => args.Target != null && args.Target.InternalID == \"{MerchantNPC.InternalID}\" && args.Item != null && args.Item.Id_nb == \"{RequiredItem.Id_nb}\"",
                    Target = MerchantNPC.Name,
                    AllowAdd = true,
                },
                Results = new List<DBTriggerResult>()
                {
                    new DBTriggerResult()
                    {
                        TriggerID = "",
                        Type = ETriggerResult.AdvanceQuestStep.GetStringValue()
                    }
                }
            });

            // Set the merchant NPC as the first step target
            if (QuestGen.FirstStepTarget == null)
            {
                QuestGen.FirstStepTarget = MerchantNPC;
            }

            return DBStep;
        }

        /// <summary>
        /// Determines if an item is craftable based on its object type
        /// </summary>
        /// <param name="item">The item template to check</param>
        /// <returns>True if the item is craftable</returns>
        private bool IsCraftableItem(DbItemTemplate item)
        {
            return true;
        }

        static List<DbCraftedItem> craftedItemCache = null;

        /// <summary>
        /// Gets the crafting skill required to craft the specified item
        /// </summary>
        /// <param name="item">The item template to check</param>
        /// <returns>The required crafting skill, or NoCrafting if not found</returns>
        private eCraftingSkill GetCraftingSkillForItem(DbItemTemplate item)
        {
            return CraftingMgr.GetCraftingSkill(item.Object_Type);
        }

        /// <summary>
        /// Gets a user-friendly display name for a crafting skill
        /// </summary>
        /// <param name="craftingSkill">The crafting skill enum value</param>
        /// <returns>A friendly display name for the crafting skill</returns>
        private string GetCraftingSkillDisplayName(eCraftingSkill craftingSkill)
        {
            switch (craftingSkill)
            {
                case eCraftingSkill.WeaponCrafting:
                    return "Weaponcrafting";
                case eCraftingSkill.ArmorCrafting:
                    return "Armorcrafting";
                case eCraftingSkill.SiegeCrafting:
                    return "Siegecrafting";
                case eCraftingSkill.Alchemy:
                    return "Alchemy";
                case eCraftingSkill.MetalWorking:
                    return "Metalworking";
                case eCraftingSkill.LeatherCrafting:
                    return "Leathercrafting";
                case eCraftingSkill.ClothWorking:
                    return "Clothworking";
                case eCraftingSkill.GemCutting:
                    return "Gemcutting";
                case eCraftingSkill.HerbalCrafting:
                    return "Herbalcrafting";
                case eCraftingSkill.Tailoring:
                    return "Tailoring";
                case eCraftingSkill.Fletching:
                    return "Fletching";
                case eCraftingSkill.SpellCrafting:
                    return "Spellcrafting";
                case eCraftingSkill.WoodWorking:
                    return "Woodworking";
                case eCraftingSkill.BasicCrafting:
                    return "Basic Crafting";
                default:
                    return "Crafting";
            }
        }
    }
} 