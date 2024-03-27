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
            }
            return crafterName;
        }
        public static bool HandleGenericEnhancement(GamePlayer player, DbInventoryItem weapon, eCraftingSkill craftSkill, List<eCraftingSkill> secondarySkills, string barsId)
        {
            EnhancementPreviewResponse previewResponse = PreviewEnhancement(player, weapon, craftSkill, true);
            if (!string.IsNullOrEmpty(previewResponse.Error))
            {
                Console.WriteLine($"Enhancement Error: {previewResponse.Error}");
                return false;
            }
            EnhancementPreview preview = previewResponse.Previews.Where(a => a.BarsId == barsId).FirstOrDefault();
            if (preview == null)
            {
                player.Out.SendMessage($"Something went very wrong", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return false;
            }
            if (preview.BarsCount < preview.Salvage.Count)
            {
                player.Out.SendMessage($"You don't have enough materials! You have {preview.BarsCount}, you need {preview.Salvage.Count}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return false;
            }






            player.Inventory.RemoveItem(weapon);
            player.Inventory.RemoveCountFromStack(preview.Bars, preview.Salvage.Count);
            DbItemUnique unique = new DbItemUnique(weapon.Template);


            //bool canImproveItem = EnhancementManager.CanImproveItem(player, weapon, craftSkill, out tierGap);






            /*
             * 30 Weaponcraft, Item level 22
             *      playerCraftTier: 1
             *      itemTier: 4
             *      combinedTier: 2
             *      effectiveTierDifference: -2
             *      oldpts: 8
             *      pts: abs(effective) * 2
             *      pts: 4
             *      
             * 250 Weaponcraft, Item level 22
             *      playerCraftTier: 3
             *      itemTier: 4
             *      combinedTier: 3
             *      effectiveTierDifference: -1
             *      oldpts: 9
             *      pts: abs(effective) * 2
             *      pts: 2
             * 
             * 
             * 
             */

            int qualIncrease = unique.Quality - weapon.Quality;
            int levelIncrease = unique.Level - weapon.Level;


            if (preview.QualityIncrease > 0)
            {
                unique.Quality += preview.QualityIncrease;
                if (unique.Quality > 100) unique.Quality = 100;
            }
            if (preview.LevelIncrease > 0)
            {
                unique.Level += preview.LevelIncrease;
                if (unique.Level > 50) unique.Level = 50;
            }
            

            if (preview.Points < 0)
            {
                player.Out.SendMessage($"Your {CraftingMgr.GetSkillFriendlyName(craftSkill)} skills are too powerful to gain crafting skill points for enhancing {weapon.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else
            {
                player.GainCraftingSkill(player.CraftingPrimarySkill, preview.Points);

                foreach (eCraftingSkill skill in secondarySkills)
                {
                    int secondaryPoints = (int)(preview.Points);
                    player.GainCraftingSkill(skill, secondaryPoints);
                }
                player.Out.SendUpdateCraftingSkills();
            }

            if (unique.Description == null)
            {
                unique.Description = "";
            }
            
            unique.Description += "\nUpgraded by " + previewResponse.CrafterName + " " + player.Name;


            
            for (int i = 0; i < 10; i++)
            {
                eProperty iProp = (eProperty)unique.GetBonusType2(i);
                if (iProp.ToString().StartsWith("Focus_") || iProp == eProperty.AllFocusLevels)
                {
                    switch (i)
                    {
                        case 0:
                            unique.Bonus1 = unique.Level;
                            break;
                        case 1:
                            unique.Bonus2 = unique.Level;
                            break;
                        case 2:
                            unique.Bonus3 = unique.Level;
                            break;
                        case 3:
                            unique.Bonus4 = unique.Level;
                            break;
                        case 4:
                            unique.Bonus5 = unique.Level;
                            break;
                        case 5:
                            unique.Bonus6 = unique.Level;
                            break;
                        case 6:
                            unique.Bonus7 = unique.Level;
                            break;
                        case 7:
                            unique.Bonus8 = unique.Level;
                            break;
                        case 8:
                            unique.Bonus9 = unique.Level;
                            break;
                        case 9:
                            unique.Bonus10 = unique.Level;
                            break;
                    }
                }
            }

            GameServer.Database.AddObject(unique);
            DbInventoryItem newInventoryItem = GameInventoryItem.Create(unique as DbItemTemplate);
            if (weapon.IsCrafted)
                newInventoryItem.IsCrafted = true;
            if (weapon.Creator != "")
                newInventoryItem.Creator = weapon.Creator;
            newInventoryItem.Count = 1;

            player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, newInventoryItem);
            player.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { newInventoryItem });

            player.Notify(GamePlayerEvent.EnhanceItem, player, new EnhanceEventArgs(weapon));


            if (player.Group == null)
            {
                player.GainExperience(eXPSource.Crafting, preview.ExpReward);
            }
            else
            {
                foreach (GamePlayer p in player.Group.GetPlayersInTheGroup())
                {
                    p.GainExperience(eXPSource.Crafting, preview.ExpReward);
                }
            }

            player.SaveIntoDatabase();
            if (qualIncrease > 0)
            {
                player.Out.SendMessage($"You have successfully improved the quality of the {weapon.Name} by {qualIncrease}%.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            if (levelIncrease > 0)
            {
                player.Out.SendMessage($"You have successfully improved the power of the {weapon.Name} by {levelIncrease} levels.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            return true;
        }

        public static EnhancementPreviewResponse PreviewEnhancement(GamePlayer player, DbInventoryItem weapon, eCraftingSkill craftSkill, bool inclBars)
        {

            string crafterName = GetCrafterName(craftSkill);
            if (EnhancementManager.CanEnhanceItem(player, weapon, craftSkill) != eEnhancementError.None)
            {
                return new EnhancementPreviewResponse()
                {
                    Error = $"Something went wrong"
                };
            }
            SalvageCalculator calc = new SalvageCalculator();
            SalvageReturn salvage = calc.GetSalvage(player, weapon, true);

            // List<DbInventoryItem> tradeItems = player.TradeWindow.TradeItems.ToList();
            //List<DbInventoryItem> tradeItems = player.TradeWindow.TradeItems.ToList();
            //List<SalvageMaterial> validSalvageMats = EnhancementManager.SALVAGE_MATERIALS.Where(A => A.Realm == player.Realm && (int)A.Type == salvage.MaterialType).ToList();
            var inventoryBars = player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack).Where(a => EnhancementManager.SALVAGE_MATERIALS.Exists(A => a.Id_nb == A.Id_nb && A.Realm == player.Realm && (int)A.Type == salvage.MaterialType)).ToList();

            //List <SalvageMaterial> validSalvageMats = EnhancementManager.SALVAGE_MATERIALS.Where(A => inventoryIdNbs.ContainsKey(A.Id_nb) && A.Realm == player.Realm && (int)A.Type == salvage.MaterialType).ToList();

            /*
            DbInventoryItem bars = tradeItems.Where(a => validSalvageMats.Where(b => b.Id_nb == a.Id_nb).FirstOrDefault() != null && a.Count >= salvage.Count).FirstOrDefault();
            if (bars == null)
            {
                string str = $"You are missing materials, you can use one of the following:\n";
                foreach (var mat in validSalvageMats)
                {
                    DbItemTemplate item = GameServer.Database.FindObjectByKey<DbItemTemplate>(mat.Id_nb);
                    str += $" {salvage.Count} {item.Name}\n";
                }
                player.Out.SendMessage(str, eChatType.CT_System, eChatLoc.CL_SystemWindow);

                return new EnhancementPreviewResponse()
                {
                    Error = str
                };
            }*/

            //SalvageMaterial salvageMat = EnhancementManager.SALVAGE_MATERIALS.Where(a => a.Realm == player.Realm && a.Id_nb == bars.Id_nb).FirstOrDefault();
            List<EnhancementPreview> previews = new List<EnhancementPreview>();

            var potentialMaterials = EnhancementManager.SALVAGE_MATERIALS.Where(a => a.Realm == player.Realm && (int)a.Type == salvage.MaterialType).ToList();
            foreach (SalvageMaterial bars in potentialMaterials.OrderBy(a => a.Tier))
            {
                DbItemTemplate barsDbItem = GameServer.Database.FindObjectByKey<DbItemTemplate>(bars.Id_nb);
                //SalvageMaterial salvageMat = EnhancementManager.SALVAGE_MATERIALS.Where(a => a.Realm == player.Realm && a.Id_nb == bars.Id_nb).FirstOrDefault();
                DbInventoryItem item = inventoryBars.Where(a => a.Id_nb == bars.Id_nb).FirstOrDefault();
  

                int playerCraftSkill = player.GetCraftingSkillValue(craftSkill);
                int playerCraftSkillTier = (int)Math.Floor((double)playerCraftSkill / 100) + 1;

                int combinedTier = (int)Math.Floor(((double)playerCraftSkillTier + (double)bars.Tier) / 2);


                int itemCraftSkill = weapon.Level * 20;
                int itemTier = EnhancementManager.GetSkillTier(itemCraftSkill);

                //combinedTier = 5
                //itemTier = 2
                //effectiveTierDifference = 3
                //effectiveTierDifference2 = -3
                //10 - (-3) = 13


                //combinedTier = 0
                //itemTier = 2
                //effectiveTierDifference = -2
                //effectiveTierDifference2 = 2

                //int effectiveTierDifference = combinedTier - itemTier;
                int effectiveTierDifference = itemTier - combinedTier;



                int points = (10 - effectiveTierDifference);
                if (itemTier < playerCraftSkillTier - 1)
                {
                    points = 0;
                }
                if (points > 10)
                {
                    player.Out.SendMessage($"[Tip] You can use lower value materials in order to gain the same amount of craft skill points!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    points = 10;
                }
                int qualLevelBuff = (5 - effectiveTierDifference);
                if (qualLevelBuff > 5) qualLevelBuff = 5;


                long xp = CraftingMgr.GetXPGainForRecipe(weapon.Level * 20, player.Level);
                if (player.Group != null)
                {
                    xp = xp / player.Group.GetPlayersInTheGroup().Count;
                }
                EnhancementPreview preview = new EnhancementPreview()
                {
                    BarsId = bars.Id_nb,
                    BarsCount = item != null ? item.Count : 0,
                    BarsNeeded = salvage.Count,
                    Skill = craftSkill,
                    ExpReward = xp,
                    Points = points,
                    QualityIncrease = qualLevelBuff,
                    LevelIncrease = qualLevelBuff,
                    Tier = bars.Tier,
                    CombinedTier = combinedTier,
                    ItemTier = itemTier,
                    EffectiveTierDifference = effectiveTierDifference,
                    Name = barsDbItem.Name,
                    Model = barsDbItem.Model
                };
                if (inclBars)
                {
                    preview.Bars = item;
                    preview.Salvage = salvage;
                }
                previews.Add(preview);
            }
            EnhancementPreviewResponse response = new EnhancementPreviewResponse()
            {
                Skill = craftSkill,
                CrafterName = crafterName,
                Previews = previews.OrderByDescending(a => a.Tier).ToList()

            };

            return response;
        }
        public static eEnhancementError CanEnhanceItem(GamePlayer player, DbInventoryItem item, eCraftingSkill craftSkill, bool ignoreCraftCheck = false)
        {
            string crafterName = GetCrafterName(craftSkill);
            if (item.Description.Contains($"Upgraded by {crafterName}"))
            {
                return eEnhancementError.AlreadyEnhanced;
            }

            if (item.OwnerID != player.ObjectId)
            {
                player.Out.SendMessage($"This item is no longer yours!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return eEnhancementError.NoLongerYours;
            }
            if (item.Level > player.Level + 5)
            {
                player.Out.SendMessage($"This item is too powerful for you to enhance!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return eEnhancementError.TooPowerful;
            }

            eCraftingSkill itemCraftSkill = CraftingMgr.GetCraftingSkill(item);
            if (itemCraftSkill != craftSkill && ignoreCraftCheck == false)
            {
                player.Debug($"You need {itemCraftSkill} to enhance this item");
                player.Out.SendMessage($"You are not trained to enhance this item!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return eEnhancementError.NotTrained;
            }


            int itemCraftSkillLevel = item.Level * 20;
            int playerCraftSkillLevel = player.GetCraftingSkillValue(itemCraftSkill);
            player.Debug($"itemCraftraft: {itemCraftSkillLevel}, playerCraft: {playerCraftSkillLevel}");

            int itemTier = GetSkillTier(itemCraftSkillLevel);
            int playerTier = GetSkillTier(playerCraftSkillLevel);
            int diff = 5 - (itemTier - playerTier);
            player.Debug($"itemTier: {itemTier}, playerTier: {playerTier}, diff: {diff}");

            //Level 25 item = 500
            //Player has 300 

            //Item = 500 (lvl 25), Player = 500.   Gap  = 5
            //Item = 500 (lvl 25), Player = 300.   Gap = 3
            //Item = 1000 (lvl 50), Player = 50.   Gap = (5 - (10 - 0)) =  (5 - 10) = -5


            //Gap = 5 - (Item - Player)


            return eEnhancementError.None;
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
        public List<EnhancementPreview> Previews
        {
            get;
            set;
        }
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
        public int Points { get; set; }
        public int QualityIncrease { get; set; }
        public int LevelIncrease { get; set; }
        public DbInventoryItem Bars { get; internal set; }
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
    }
}
