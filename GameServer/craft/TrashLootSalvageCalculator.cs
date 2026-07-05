/*
 * DAWN OF LIGHT - The first free open source DAoC server emulator
 *
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307, USA.
 *
 *
 * The following changes to item extensions are needed in the database
 * for this calculator to work
 *

 */


using System.Text.RegularExpressions;

using DOL.Database;
using DOL.GS.API;
using System.Collections.Generic;
using DOL.GS.ServerProperties;
using log4net;
using System.Reflection;
using System;
using DOL.Events;

namespace DOL.GS.SalvageCalc
{
    public class TrashlootSalvage
    {
        public string ItemType { get; set; }
        public List<(string, string)> Items { get; set; }
    }

    public class TrashLootSalvageCalculator
    {


        private static readonly List<(int CraftSkill, string MaterialName, string ItemId)> StaticSalvageData = new List<(int CraftSkill, string MaterialName, string ItemId)>()
        {
            { (8, "dried dandelion", "dbe_727928") },
            { (8, "forget-me-not", "dbe_567398") },
            { (8, "wilted poppy", "dbe_738628") },
            { (8, "four leaf clover", "dbe_384824") },
            { (8, "spool of wire", "dbe_46718") },
            { (8, "patch of hair", "dbe_90274") },
            { (8, "dried dandelion", "dbe_727928") },
            { (8, "forget-me-not", "dbe_567398") },
            { (8, "wilted poppy", "dbe_738628") },
            { (8, "four leaf clover", "dbe_384824") },
            { (8, "worn bag", "dbe_359699") },
            { (8, "fresh mushroom", "dbe_182868") },
            { (8, "tattered rope", "dbe_242075") },
            { (8, "patch of hair", "dbe_90274") },
            { (8, "tattered rope", "dbe_242075") },
            { (8, "scrap of cloth", "dbe_730763") },
            { (8, "wild herbs", "dbe_926292") },
            { (8, "wild herbs", "dbe_926292") },
            { (8, "patch of hair", "dbe_90274") },
            { (8, "fresh mushroom", "dbe_182868") },
            { (8, "wild herbs", "dbe_926292") },
            { (8, "scrap of cloth", "dbe_730763") },
            { (8, "scrap of cloth", "dbe_730763") },
            { (8, "scrap of cloth", "dbe_730763") },
            { (8, "silken thread", "dbe_389344") },
            { (7, "tattered backpack", "dbe_286109") },
            { (7, "sliced ear", "dbe_742532") },
            { (7, "animal pelt", "dbe_146511") },
            { (7, "small fish", "dbe_700701") },
            { (7, "rabbit foot", "dbe_897150") },
            { (7, "animal pelt", "dbe_146511") },
            { (7, "large fish", "dbe_715777") },
            { (7, "scrap of skin", "dbe_70333") },
            { (7, "rotting human hand", "dbe_446457") },
            { (7, "severed human leg", "dbe_597681") },
            { (7, "chopped toe", "dbe_418908") },
            { (7, "decomposing head", "dbe_60812") },
            { (7, "scrap of skin", "dbe_70333") },
            { (7, "worn baldric", "dbe_175068") },
            { (7, "rotting human hand", "dbe_446457") },
            { (7, "severed human leg", "dbe_597681") },
            { (7, "decomposing head", "dbe_60812") },
            { (7, "sliced tail", "dbe_123500") },
            { (7, "reptile scales", "dbe_768506") },
            { (7, "scarred paw", "dbe_693103") },
            { (7, "sliced tail", "dbe_123500") },
            { (7, "torn ear", "dbe_589195") },
            { (7, "animal pelt", "dbe_146511") },
            { (7, "scrap of skin", "dbe_70333") },
            { (7, "bark skin", "dbe_579090") },
            { (7, "scrap of skin", "dbe_70333") },
            { (7, "scrap of skin", "dbe_70333") },
            { (7, "torn wing", "dbe_805694") },
            { (7, "sliced tail", "dbe_123500") },
            { (7, "reptile scales", "dbe_768506") },
            { (7, "torn wing", "dbe_805694") },
            { (14, "scroll tube", "dbe_458918") },
            { (14, "wooden box", "dbe_523150") },
            { (14, "charred torch", "dbe_953244") },
            { (14, "used plate", "dbe_17736") },
            { (14, "wooden dice", "dbe_138971") },
            { (14, "empty dye pot", "dbe_397596") },
            { (14, "small basket", "dbe_224264") },
            { (14, "scribbled note", "dbe_853323") },
            { (14, "scroll tube", "dbe_458918") },
            { (14, "animal figurine", "dbe_7600") },
            { (14, "small basket", "dbe_224264") },
            { (14, "driftwood totem", "dbe_957924") },
            { (14, "humanoid figurine", "dbe_766361") },
            { (14, "broken splinter", "dbe_71972") },
            { (14, "dusty scroll", "dbe_284759") },
            { (14, "broken splinter", "dbe_71972") },
            { (14, "hardwood chest", "dbe_946325") },
            { (14, "timeworn book", "dbe_744820") },
            { (14, "entangled vine", "dbe_972077") },
            { (14, "twig bundle", "dbe_884259") },
            { (14, "broken splinter", "dbe_71972") },
            { (14, "entangled vine", "dbe_972077") },
            { (14, "broken splinter", "dbe_71972") },
            { (14, "entangled vine", "dbe_972077") },
            { (14, "twig bundle", "dbe_884259") },
            { (14, "rotting branch", "dbe_142358") },
            { (14, "old root", "dbe_209073") },
            { (14, "old wand", "dbe_403660") },
            { (14, "old wand", "dbe_403660") },
            { (14, "humanoid figurine", "dbe_766361") },
            { (14, "broken splinter", "dbe_71972") },
            { (14, "hardwood chest", "dbe_946325") },
            { (14, "rotting branch", "dbe_142358") },
            { (14, "old cask", "dbe_72430") },
            { (6, "silver coin", "dbe_562730") },
            { (6, "brass coin", "dbe_402282") },
            { (6, "decorated brooch", "dbe_714006") },
            { (6, "fishing hooks", "dbe_721316") },
            { (6, "can of bait", "dbe_499112") },
            { (6, "polished mirror", "dbe_423622") },
            { (6, "silver key", "dbe_329791") },
            { (6, "pile of old coins", "dbe_582732") },
            { (6, "golden earring", "dbe_53624") },
            { (6, "silver earring", "dbe_595604") },
            { (6, "amber nugget", "dbe_726872") },
            { (6, "pearl", "dbe_306145") },
            { (6, "moonstone", "dbe_38293") },
            { (6, "decorated brooch", "dbe_714006") },
            { (6, "fishing hooks", "dbe_721316") },
            { (6, "can of bait", "dbe_499112") },
            { (6, "drinking horn", "dbe_137081") },
            { (6, "rusted animal trap", "dbe_132562") },
            { (6, "amber nugget", "dbe_726872") },
            { (6, "heliodor", "dbe_886044") },
            { (6, "yellow tourmaline", "dbe_172037") },
            { (6, "moonstone", "dbe_38293") },
            { (6, "bronze key", "dbe_254398") },
            { (6, "polished onyx", "dbe_306537") },
            { (6, "black diamond", "dbe_671225") },
            { (6, "onyx", "dbe_990399") },
            { (6, "obsidian", "dbe_69180") },
            { (6, "blood red ruby", "dbe_862545") },
            { (6, "polished onyx", "dbe_306537") },
            { (6, "decorated brooch", "dbe_714006") },
            { (6, "golden key", "dbe_38841") },
            { (6, "red spinel", "dbe_976178") },
            { (6, "purple amethyst", "dbe_904050") },
            { (6, "rough diamond", "dbe_191513") },
            { (6, "black opal", "dbe_611321") },
            { (6, "green emerald", "dbe_475545") },
            { (6, "zircon", "dbe_556013") },
            { (6, "kunzite", "dbe_745487") },
            { (6, "cat eyes apatite", "dbe_953271") },
            { (6, "polished onyx", "dbe_306537") },
            { (6, "violet diamond", "dbe_36666") },
            { (6, "red diamond", "dbe_639533") },
            { (6, "blood red ruby", "dbe_862545") },
            { (6, "green tourmaline", "dbe_815980") },
            { (6, "chrysoprase", "dbe_990758") },
            { (6, "black diamond", "dbe_671225") },
            { (6, "topaz", "dbe_539009") },
            { (6, "heliodor", "dbe_886044") },
            { (6, "obsidian", "dbe_69180") },
            { (6, "rhodolite", "dbe_319823") },
            { (6, "broken tusk", "dbe_258534") },
            { (6, "damaged hoof", "dbe_867154") },
            { (6, "rusted animal trap", "dbe_132562") },
            { (6, "heliodor", "dbe_886044") },
            { (6, "turquoise", "dbe_512388") },
            { (6, "azurite", "dbe_879253") },
            { (6, "obsidian", "dbe_69180") },
            { (6, "kornerupine", "dbe_538193") },
            { (6, "alexandrite", "dbe_91643") },
            { (6, "carnelian", "dbe_197031") },
            { (6, "sphene", "dbe_399721") },
            { (6, "pile of old coins", "dbe_582732") },
            { (6, "lapis lazuli", "dbe_467390") },
            { (6, "purple amethyst", "dbe_904050") },
            { (6, "yellow tourmaline", "dbe_172037") },
            { (6, "yellow topaz", "dbe_839920") },
            { (6, "onyx", "dbe_990399") },
            { (6, "moonstone", "dbe_38293") },
            { (6, "jade", "dbe_205448") },
            { (6, "aventurine", "dbe_921833") },
            { (6, "pearl", "dbe_306145") },
            { (6, "peridot", "dbe_399573") },
            { (6, "alexandrite", "dbe_91643") },
            { (6, "carnelian", "dbe_197031") },
            { (6, "sphene", "dbe_399721") },
            { (6, "pile of old coins", "dbe_582732") },
            { (6, "yellow tourmaline", "dbe_172037") },
            { (6, "azurite", "dbe_879253") },
            { (6, "topaz", "dbe_539009") },
            { (6, "jade", "dbe_205448") },
            { (6, "chrysoprase", "dbe_990758") },
            { (6, "malachite", "dbe_646058") },
            { (6, "aventurine", "dbe_921833") },
            { (6, "violet diamond", "dbe_36666") },
            { (6, "red diamond", "dbe_639533") },
            { (6, "cat eyes opal", "dbe_792189") },
            { (6, "peridot", "dbe_399573") },
            { (6, "kornerupine", "dbe_538193") },
            { (6, "rhodolite", "dbe_319823") },
            { (6, "kunzite", "dbe_745487") },
            { (6, "chrome diopside", "dbe_875335") },
            { (6, "zircon", "dbe_556013") },
            { (6, "chitin leg tip", "dbe_957420") },
            { (6, "dented carapace", "dbe_847487") },
            { (6, "thick carapace", "dbe_326415") },
            { (6, "water opal", "dbe_904567") },

        };
        private static readonly Dictionary<string, (eCraftingSkill CraftSkill, string MaterialName)> StaticSalvageDataByItemId = BuildStaticSalvageDataByItemId();

        private static Dictionary<string, (eCraftingSkill CraftSkill, string MaterialName)> BuildStaticSalvageDataByItemId()
        {
            Dictionary<string, (eCraftingSkill CraftSkill, string MaterialName)> lookup = new Dictionary<string, (eCraftingSkill CraftSkill, string MaterialName)>(StringComparer.OrdinalIgnoreCase);

            foreach ((int craftSkill, string materialName, string itemId) in StaticSalvageData)
            {
                if (string.IsNullOrWhiteSpace(itemId) || lookup.ContainsKey(itemId))
                {
                    continue;
                }

                lookup.Add(itemId, ((eCraftingSkill)craftSkill, materialName));
            }

            return lookup;
        }

        public static bool TryGetCraftSkillForLootId(string itemId, out eCraftingSkill craftSkill)
        {
            craftSkill = eCraftingSkill.BasicCrafting;

            if (string.IsNullOrWhiteSpace(itemId))
            {
                return false;
            }

            if (!StaticSalvageDataByItemId.TryGetValue(itemId, out (eCraftingSkill CraftSkill, string MaterialName) data))
            {
                return false;
            }

            craftSkill = data.CraftSkill;
            return true;
        }

        public static bool TryGetDefaultMaterialIdForLoot(string itemId, out string materialId)
        {
            materialId = string.Empty;

            if (!TryGetCraftSkillForLootId(itemId, out eCraftingSkill craftSkill))
            {
                return false;
            }

            if (!TrashlootLootGen.TrashlootTier.TryGetValue(itemId, out int trashlootTier))
            {
                return false;
            }

            SalvageCalculator.Init();

            int tier = Math.Clamp(trashlootTier - 1, 0, 9);
            materialId = craftSkill switch
            {
                eCraftingSkill.ClothWorking => SalvageCalculator.ClothSalvageList[tier],
                eCraftingSkill.LeatherCrafting => SalvageCalculator.LeatherSalvageList[tier],
                eCraftingSkill.MetalWorking => SalvageCalculator.MetalSalvageList[tier],
                eCraftingSkill.WoodWorking => SalvageCalculator.WoodSalvageList[tier],
                _ => string.Empty
            };

            return !string.IsNullOrWhiteSpace(materialId);
        }

        public static eCraftingSkill GetCraftSkillForLoot(DbInventoryItem item)
        {
            if (item == null || !TryGetCraftSkillForLootId(item.Id_nb, out eCraftingSkill craftSkill))
            {
                //log.Info("TrasHLootSalvageCalculator - nothing for " + item.Name);
                return eCraftingSkill.BasicCrafting;
            }
            return craftSkill;
            /*
            switch (data.Item1)
            {
                case 1:
                    return eCraftingSkill.ClothWorking;
                case 2:
                    return eCraftingSkill.LeatherCrafting;
                case 3:
                    return eCraftingSkill.WoodWorking;
                case 4:
                    return eCraftingSkill.MetalWorking;
            }
            return eCraftingSkill.BasicCrafting;*/
        }

        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public SalvageReturn GetSalvage(GamePlayer Player, DbInventoryItem Item)
        {
            SalvageReturn Yield = new SalvageReturn();

            //Set some default return values for the returning fuction
            Yield.ID = string.Empty;
            Yield.Count = 0;

            int ObjectType = Item.Object_Type;
            string Description = Item.Description;
            int ItemType = Item.Item_Type;
            int Extension = (int)Item.SalvageExtension;

            /*  Use Extension 0 - 3 for crafted armor
             *  Extension 0 = Lower Class
             *  Extension 1 = Middle Class
             *  Extension 2 = Upper Class
             *  Extension 3 = High Class
            */

            //Determine Item Level
            //For weapons (DPS - 1.2) / .3 = level.
            //For cloth, AF = level.
            //For other armors, AF/2 = level.

            if (!TryGetCraftSkillForLootId(Item.Id_nb, out eCraftingSkill craftSkill))
            {
                log.Error($"Can not find static salvage data for {Item.Id_nb}");
                return new SalvageReturn() { Count = 0, };
            }

            if (!TrashlootLootGen.TrashlootTier.TryGetValue(Item.Id_nb, out int trashlootTier))
            {
                log.Error($"Can not salvage {Item.Id_nb}");
                return new SalvageReturn() { Count = 0, };
            }
            int tier = trashlootTier - 1;
            int trashTier = trashlootTier - 1;

            //TrashlootLootGen

            int playerCraftSkill = Player.GetCraftingSkillValue(craftSkill);
            int playerCraftSkillTier = (int)Math.Floor((double)playerCraftSkill / 100);
            if (playerCraftSkillTier == -1)
            {
                Player.Debug($"No craftskill, reset tier to 0 skill: {craftSkill.ToString()}");
                tier = 0;
            } else if (playerCraftSkillTier < tier)
            {
                Player.Debug($"craftSkillTier {playerCraftSkillTier} - tier.was: {tier} has {playerCraftSkill} of {craftSkill.ToString()}");
                tier = playerCraftSkillTier; 
            }

            //Player.Say($"For trashloot we're basing it on {secondarySkill} skill");
            double itemLevelToBaseOn = ((tier) * 5) + 1;
            Player.Debug($"Salvaging this {trashTier} trashTier based on itemLevel {itemLevelToBaseOn} tier: {tier} craftSkill: {craftSkill}");
            if (itemLevelToBaseOn < 1)
                itemLevelToBaseOn = 1;

            if (itemLevelToBaseOn > 51)
                itemLevelToBaseOn = 51;


            eObjectType armorType = eObjectType.HouseNPC;
            switch (craftSkill)
            {
                case eCraftingSkill.MetalWorking:
                    if (Player.Realm == eRealm.Albion || Player.Realm == eRealm.Midgard)
                    {
                        armorType = eObjectType.Chain;
                    } else
                    {
                        armorType = eObjectType.Scale;
                    }
                    break;
                case eCraftingSkill.ClothWorking:
                    armorType = eObjectType.Cloth;
                    break;
                case eCraftingSkill.LeatherCrafting:
                    armorType = eObjectType.Leather;
                    break;
                case eCraftingSkill.WoodWorking:
                    armorType = eObjectType.Staff;
                    break;
                default:
                    Player.Debug($"{craftSkill} type isn't supported yet, please tell us in discord");
                    return new SalvageReturn() { Count = 0, };

            }

            DbInventoryItem item = new DbInventoryItem()
            {
                Object_Type = (int)armorType,
                Item_Type = (int)eInventorySlot.HeadArmor,
                Level = (int)itemLevelToBaseOn,
                Realm = (int)Player.Realm,
                PackageID = "trashloot"
            };
            if (craftSkill == eCraftingSkill.WoodWorking)
            {
                item.Object_Type = (int)eObjectType.Staff;
                item.Item_Type = (int)eObjectType.TwoHandedWeapon;
            }
            /* var item = salvageData
                 .Where(A => A.Item1 == itemLevelToBaseOn && A.Item2 == (int)Player.Realm && A.Item3 == (int)craftSkill)
                 .FirstOrDefault();
             if (item.Item1 == 0)
             {
                 log.Error($"no static salvage data for {Item.Id_nb}");
                 Player.Say($"Item1 is 0 for itemLevelToBaseOn:{itemLevelToBaseOn}");
                 return new SalvageReturn() { Count = 0, };
             }*/

            SalvageCalculator calc = new SalvageCalculator();
            var  normalCalc = calc.GetSalvage(Player, item, false, tier);
            normalCalc.Count = normalCalc.Count / 3;
            if (normalCalc.Count > 1) normalCalc.Count = 1;
            return normalCalc;
            /*
            //int tier = (int)Math.Floor((double)secondarySkill / 100) + 1;
            return new SalvageReturn()
            {
                Count = item.Item5,
                ID = item.Item4,
                Skill = playerCraftSkill,
                Level = Item.Level,
                Material = item.Item4,
                MSRP = 100,
                Tier = tier
            };*/
        }

        //Not in use
        private int CalculateLoss(GamePlayer player, int SubSkill, int ItemSkill, int SubTier)
        {
            //TODO
            return 0;
        }
    }
}
