using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.SalvageCalc;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS
{
    public  class EnhancementManager
    {
        public static readonly List<SalvageMaterial> SALVAGE_MATERIALS = new List<SalvageMaterial>()
        {
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Cloth, "woolen_cloth_squares", 0),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Leather, "rawhide_leather_squares", 0),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Wood, "rowan_wooden_boards", 0),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Metal, "bronze_metal_bars", 0),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Strips, "bronze_metal_bars", 0),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Cloth, "linen_cloth_squares", 1),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Leather, "tanned_leather_squares", 1),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Wood, "elm_wooden_boards", 1),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Metal, "iron_metal_bars", 1),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Strips, "iron_metal_bars", 1),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Cloth, "brocade_cloth_squares", 2),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Leather, "cured_leather_squares", 2),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Wood, "oaken_wooden_boards", 2),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Metal, "steel_metal_bars", 2),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Strips, "steel_metal_bars", 2),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Cloth, "silk_cloth_squares", 3),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Leather, "hard_leather_squares", 3),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Wood, "ironwood_wooden_boards", 3),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Metal, "alloy_metal_bars", 3),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Strips, "alloy_metal_bars", 3),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Cloth, "gossamer_cloth_squares", 4),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Leather, "rigid_leather_squares", 4),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Wood, "heartwood_wooden_boards", 4),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Metal, "fine_alloy_metal_bars", 4),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Strips, "fine_alloy_metal_bars", 4),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Cloth, "sylvan_cloth_squares", 5),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Leather, "embossed_leather_squares", 5),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Wood, "runewood_wooden_boards", 5),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Metal, "mithril_metal_bars", 5),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Strips, "mithril_metal_bars", 5),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Cloth, "seamist_cloth_squares", 6),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Leather, "imbued_leather_squares", 6),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Wood, "stonewood_wooden_boards", 6),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Metal, "adamantium_metal_bars", 6),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Strips, "adamantium_metal_bars", 6),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Cloth, "nightshade_cloth_squares", 7),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Leather, "runed_leather_squares", 7),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Wood, "ebonwood_wooden_boards", 7),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Metal, "asterite_metal_bars", 7),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Strips, "asterite_metal_bars", 7),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Cloth, "wyvernskin_cloth_squares", 8),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Leather, "eldritch_leather_squares", 8),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Wood, "dyrwood_wooden_boards", 8),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Metal, "netherium_metal_bars", 8),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Strips, "netherium_metal_bars", 8),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Cloth, "silksteel_cloth_squares", 9),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Leather, "tempered_leather_squares", 9),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Wood, "duskwood_wooden_boards", 9),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Metal, "arcanium_metal_bars", 9),
            new SalvageMaterial(eRealm.Albion, SalvageMaterialType.Strips, "arcanium_metal_bars", 9),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Cloth, "woolen_cloth_squares", 0),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Leather, "rawhide_leather_squares", 0),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Wood, "rowan_wooden_boards", 0),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Metal, "bronze_metal_bars", 0),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Strips, "bronze_metal_bars", 0),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Cloth, "linen_cloth_squares", 1),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Leather, "tanned_leather_squares", 1),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Wood, "elm_wooden_boards", 1),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Metal, "iron_metal_bars", 1),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Strips, "iron_metal_bars", 1),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Cloth, "brocade_cloth_squares", 2),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Leather, "cured_leather_squares", 2),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Wood, "oaken_wooden_boards", 2),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Metal, "steel_metal_bars", 2),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Strips, "steel_metal_bars", 2),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Cloth, "silk_cloth_squares", 3),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Leather, "hard_leather_squares", 3),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Wood, "ironwood_wooden_boards", 3),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Metal, "alloy_metal_bars", 3),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Strips, "alloy_metal_bars", 3),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Cloth, "gossamer_cloth_squares", 4),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Leather, "rigid_leather_squares", 4),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Wood, "heartwood_wooden_boards", 4),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Metal, "fine_alloy_metal_bars", 4),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Strips, "fine_alloy_metal_bars", 4),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Cloth, "sylvan_cloth_squares", 5),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Leather, "embossed_leather_squares", 5),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Wood, "runewood_wooden_boards", 5),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Metal, "mithril_metal_bars", 5),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Strips, "mithril_metal_bars", 5),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Cloth, "seamist_cloth_squares", 6),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Leather, "imbued_leather_squares", 6),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Wood, "stonewood_wooden_boards", 6),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Metal, "adamantium_metal_bars", 6),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Strips, "adamantium_metal_bars", 6),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Cloth, "nightshade_cloth_squares", 7),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Leather, "runed_leather_squares", 7),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Wood, "ebonwood_wooden_boards", 7),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Metal, "asterite_metal_bars", 7),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Strips, "asterite_metal_bars", 7),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Cloth, "wyvernskin_cloth_squares", 8),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Leather, "eldritch_leather_squares", 8),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Wood, "dyrwood_wooden_boards", 8),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Metal, "netherium_metal_bars", 8),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Strips, "netherium_metal_bars", 8),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Cloth, "silksteel_cloth_squares", 9),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Leather, "tempered_leather_squares", 9),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Wood, "duskwood_wooden_boards", 9),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Metal, "arcanium_metal_bars", 9),
            new SalvageMaterial(eRealm.Midgard, SalvageMaterialType.Strips, "arcanium_metal_bars", 9),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Cloth, "woolen_cloth_squares", 0),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Leather, "rawhide_leather_squares", 0),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Wood, "rowan_wooden_boards", 0),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Metal, "copper_metal_bars", 0),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Strips, "leaf_strips", 0),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Cloth, "linen_cloth_squares", 1),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Leather, "tanned_leather_squares", 1),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Wood, "elm_wooden_boards", 1),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Metal, "ferrite_metal_bars", 1),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Strips, "bone_strips", 1),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Cloth, "brocade_cloth_squares", 2),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Leather, "cured_leather_squares", 2),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Wood, "oaken_wooden_boards", 2),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Metal, "quartz_metal_bars", 2),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Strips, "vine_strips", 2),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Cloth, "silk_cloth_squares", 3),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Leather, "hard_leather_squares", 3),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Wood, "ironwood_wooden_boards", 3),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Metal, "dolomite_metal_bars", 3),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Strips, "shell_strips", 3),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Cloth, "gossamer_cloth_squares", 4),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Leather, "rigid_leather_squares", 4),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Wood, "heartwood_wooden_boards", 4),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Metal, "cobalt_metal_bars", 4),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Strips, "fossil_strips", 4),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Cloth, "sylvan_cloth_squares", 5),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Leather, "embossed_leather_squares", 5),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Wood, "runewood_wooden_boards", 5),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Metal, "carbide_metal_bars", 5),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Strips, "amber_strips", 5),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Cloth, "seamist_cloth_squares", 6),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Leather, "imbued_leather_squares", 6),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Wood, "stonewood_wooden_boards", 6),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Metal, "sapphire_metal_bars", 6),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Strips, "coral_strips", 6),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Cloth, "nightshade_cloth_squares", 7),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Leather, "runed_leather_squares", 7),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Wood, "ebonwood_wooden_boards", 7),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Metal, "diamond_metal_bars", 7),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Strips, "chitin_strips", 7),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Cloth, "wyvernskin_cloth_squares", 8),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Leather, "eldritch_leather_squares", 8),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Wood, "dyrwood_wooden_boards", 8),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Metal, "netherite_metal_bars", 8),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Strips, "petrified_strips", 8),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Cloth, "silksteel_cloth_squares", 9),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Leather, "tempered_leather_squares", 9),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Wood, "duskwood_wooden_boards", 9),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Metal, "arcanite_metal_bars", 9),
            new SalvageMaterial(eRealm.Hibernia, SalvageMaterialType.Strips, "crystalized_strips", 9),



        };

        public static List<eCraftingSkill> GetSecondaries(eCraftingSkill craftSkill)
        {
            switch (craftSkill)
            {
                case eCraftingSkill.WeaponCrafting:
                    return new List<eCraftingSkill>() {
                        eCraftingSkill.MetalWorking,
                        eCraftingSkill.WoodWorking,
                        eCraftingSkill.LeatherCrafting
                    };
                case eCraftingSkill.ArmorCrafting:
                    return new List<eCraftingSkill>() {
                        eCraftingSkill.MetalWorking,
                        eCraftingSkill.WoodWorking,
                        eCraftingSkill.ClothWorking
                    };

                case eCraftingSkill.Alchemy:
                    return new List<eCraftingSkill>() {
                        eCraftingSkill.HerbalCrafting,
                    };

                case eCraftingSkill.SpellCrafting:
                    return new List<eCraftingSkill>() {
                        eCraftingSkill.GemCutting,
                    };

                case eCraftingSkill.Fletching:
                    return new List<eCraftingSkill>() {
                        eCraftingSkill.MetalWorking,
                        eCraftingSkill.WoodWorking,
                    };
                case eCraftingSkill.Tailoring:
                    return new List<eCraftingSkill>() {
                        eCraftingSkill.LeatherCrafting,
                        eCraftingSkill.ClothWorking
                    };
            }
            return new List<eCraftingSkill>();
        }
        public static string GetCrafterName(eCraftingSkill craftSkill)
        {
            string crafterName = craftSkill.ToString();
            switch (craftSkill)
            {
                case eCraftingSkill.WeaponCrafting:
                    crafterName = "Weaponcrafter";
                    break;
                case eCraftingSkill.ArmorCrafting:
                    crafterName = "Armorcrafter";
                    break;
                case eCraftingSkill.SpellCrafting:
                    crafterName = "Spellcrafter";
                    break;
                case eCraftingSkill.Alchemy:
                    crafterName = "Alchemist";
                    break;
                case eCraftingSkill.Fletching:
                    crafterName = "Fletcher";
                    break;
                case eCraftingSkill.Tailoring:
                    crafterName = "Tailor";
                    break;
            }
            return crafterName;
        }
      
        
        /*
        public static bool CanImproveItem(GamePlayer player, DbInventoryItem item, eCraftingSkill craftSkill, out int tierGap)
        {
            int itemCraftSkillLevel = item.Level * 20;
            int playerCraftSkillLevel = player.GetCraftingSkillValue(craftSkill);
            player.Debug($"itemCraftraft: {itemCraftSkillLevel}, playerCraft: {playerCraftSkillLevel}");

            int itemTier = GetSkillTier(itemCraftSkillLevel);
            int playerTier = GetSkillTier(playerCraftSkillLevel);
            tierGap  = 5 - (itemTier - playerTier);
            player.Debug($"itemTier: {itemTier}, playerTier: {playerTier}, diff: {tierGap}");

            //Level 25 item = 500
            //Player has 300 

            //Item = 500 (lvl 25), Player = 500.   Gap  = 5
            //Item = 500 (lvl 25), Player = 300.   Gap = 3
            //Item = 1000 (lvl 50), Player = 50.   Gap = (5 - (10 - 0)) =  (5 - 10) = -5

            if (tierGap <= 0)
            {
                player.Out.SendMessage($"Your {CraftingMgr.GetSkillFriendlyName(craftSkill)} skills are too weak to improve this item's quality", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (tierGap > 5) tierGap = 5;

            return true;
        }*/

        public static int GetSkillTier(int skillLevel)
        {
            return (int)Math.Floor((double)skillLevel / 100d);
        }


    }

    public class EnhancementPreviewResponse
    {
        public eCraftingSkill Skill
        {
            get;
            set;
        }
        public string CrafterName
        {
            get;
            set;
        }
        public string Error
        {
            get;
            set;
        }
        public EnhancementPreview Preview
        {
            get;
            set;
        }
        public int EnhancementMobsRequired { get;  set; }

        /// <summary>
        /// What this enhancement grants at full strength, in a line a player can read.
        /// </summary>
        public string ResultText
        {
            get
            {
                if (Preview == null)
                    return string.Empty;

                if (DarknessFallsSealEnhancement)
                    return "Grows in level through its stages";

                return Skill switch
                {
                    eCraftingSkill.Alchemy => Preview.procValue > 0 ? $"{Preview.procName} proc · {Preview.procValue}" : string.Empty,
                    eCraftingSkill.SpellCrafting => Preview.statToAddValue <= 0
                        ? Preview.spellcraftSpellName ?? string.Empty
                        : SpellCrafting.DescribeAdaptiveResult(Preview.spellcraftSpellName, Preview.statToAddValue),
                    _ => DescribeBaseGain(Preview.LevelIncrease, Preview.QualityIncrease),
                };
            }
        }

        /// <summary>The base craft's gain, already capped at the level and quality limits.</summary>
        private static string DescribeBaseGain(int levels, int quality)
        {
            List<string> parts = new();
            if (levels > 0)
                parts.Add(levels == 1 ? "+1 level" : $"+{levels} levels");
            if (quality > 0)
                parts.Add($"+{quality}% quality");
            return parts.Count > 0 ? string.Join(" · ", parts) : "Already at the level and quality limits";
        }

        public bool DarknessFallsSealEnhancement { get; set; }
        public string SealCostId { get; set; }
        public string SealCostName { get; set; }
        public int SealCostCount { get; set; }
        public int SealCount { get; set; }
    }
    public class EnhancementPreview
    {
        public string BarsId
        {
            get;
            set;
        }
        public eCraftingSkill Skill
        {
            get;
            set;
        }
        public long ExpReward { get; set; }
        public double ExpPercentage { get; set; }
        public int Points { get; set; }
        public int EnhancerSkillPointsOnCompletion { get; set; }
        public int CrafterSkillPointsOnCompletion { get; set; }
        public int QualityIncrease { get; set; }
        public int LevelIncrease { get; set; }
        public List<DbInventoryItem> Bars { get; internal set; }
        public SalvageReturn Salvage { get; internal set; }
        public int BarsCount { get; set; }
        public int BarsNeeded { get; set; }

        public int Tier { get; set; }
        public int CombinedTier { get; set; }
        public int ItemTier { get; set; }
        public int EffectiveTierDifference { get; set; }
        public string Name
        {
            get;
            set;
        }
        public int Model
        {
            get;
            set;
        }
        public string statToAdd { get; set; }
        public int statToAddValue { get; set; }
        public Dictionary<string, int> procValues { get; set; }
        /// <summary>The single alchemy proc this enhancement grants, at full strength.</summary>
        public string procType { get; set; }
        public string procName { get; set; }
        public int procValue { get; set; }
        public string spellcraftSpellName { get; set; }
        public string spellcraftSpellDescription { get; set; }
        public int spellcraftSpellIcon { get; set; }
    }
}
