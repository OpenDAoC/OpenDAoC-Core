using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS
{
    public enum ERealmHonorSkills
    {
        None = 0,
        /*
        Mobility_HorseSpeed = 1,
        Mobility_ReleaseCity = 2,
        Mobility_GriffonRoutes = 3,
        Mobility_GroupTeleport = 4,
        Mobility_TownTeleport = 5,

        Crafting_CraftingSpeed = 200,
        Crafting_CraftSuccess = 201,
        Crafting_Masterpiece = 202,
        Crafting_GlowSkinPattern = 203,


        Trading_MarketExplorer = 400,
        Trading_DecreaseMarketFee = 401,
        Trading_UnlockTrade = 402,
        Trading_PurchaseStraight = 403,

        Collecting_IncreaseLootChance = 600,
        Collecting_ExamineLoot = 601,
        Collecting_SalvageIncrease = 602,
        Collecting_ItemTypePreference = 603,*/

        Artisan_UnlockCraftingQuests = 1,
        Artisan_IncreaseCraftingSpeed = 2,
        Artisan_IncreaseCraftSuccess = 3,
        Artisan_IncreaseSalvageReturns = 4,
        Artisan_IncreaseChanceMasterpiece = 5,
        Artisan_CraftBuyIngredients = 6,



        Huntsman_GroupExpBuff = 100,
        Huntsman_LootChance = 101,
        Huntsman_LootExamine = 102,
        Huntsman_Tinderbox = 103,
        Huntsman_Remains = 104,
        Huntsman_LootCharacterSpecific = 105,
        Huntsman_MountPattern = 106,
        Huntsman_PetPattern = 107,
        Huntsman_IncreaseMountPAtternChance = 108,





    }
    public enum ERealmHonorCategory
    {
        Artisan = 1,
        Huntsman = 2,
        Soldier = 3,

        Alpha = 10
    }
    public class RealmHonorSkill
    {
        public const string CATEGORY_ARTISAN = "Path of the Artisan";
        public const string CATEGORY_HUNTSMAN = "Path of the Huntsman";
        public const string CATEGORY_SOLDIER = "Path of the Soldier";
        public RealmHonorSkill(int tier, int maxRank, ERealmHonorCategory category, ERealmHonorSkills type, string name, string description)
        {
            Category = category;
            Type = type;
            Name = name;
            Description = description;
            Tier = tier;
            MaxRank = maxRank;
        }

        public int Tier
        {
            get;
            set;
        }
        public int MaxRank
        {
            get;
            set;
        }
        public ERealmHonorCategory Category
        {
            get;
            set;
        }
        public ERealmHonorSkills Type
        {
            get;
            set;
        }
        public string Name
        {
            get;
            set;
        }
        public string Description
        {
            get;
            set;
        }
    }
    public static class RealmHonor
    {
        public static List<RealmHonorSkill> Skills = new List<RealmHonorSkill>()
        {
            /*
            new RealmHonorSkill(1, ERealmHonorCategory.Artisan, ERealmHonorSkills.Artisan_UnlockCraftingQuests, "Unlock Crafting Quests", "-"),
            new RealmHonorSkill(2, ERealmHonorCategory.Artisan, ERealmHonorSkills.Artisan_IncreaseCraftingSpeed, "Increase Crafting Speed", "-"),

            new RealmHonorSkill(1, ERealmHonorCategory.Artisan, ERealmHonorSkills.Artisan_IncreaseCraftSuccess, "Increase Craft Success", "-"),
            new RealmHonorSkill(2, ERealmHonorCategory.Huntsman, ERealmHonorSkills.Huntsman_IncreaseLootChance, "Increase Loot Chance", "-"),*/

            new RealmHonorSkill(1, 5, ERealmHonorCategory.Alpha, ERealmHonorSkills.Huntsman_Tinderbox, "Tinder", "Unlock the ability to find Tinderboxes by killing a mob (1% per level) (not implemented yet)"),
            new RealmHonorSkill(1, 5, ERealmHonorCategory.Alpha, ERealmHonorSkills.Artisan_IncreaseCraftingSpeed, "Fast Hands", "Increases crafting speed by 25% per level"),
            new RealmHonorSkill(1, 5,ERealmHonorCategory.Alpha, ERealmHonorSkills.Artisan_IncreaseCraftSuccess, "Smooth Hands", "Increases chance to successfully craft an item by 3% per level"),

            new RealmHonorSkill(2, 5,ERealmHonorCategory.Alpha, ERealmHonorSkills.Artisan_IncreaseSalvageReturns, "Master Recycler", "Increases the amount of all salvaged materials by +1 per level"),
            new RealmHonorSkill(2, 5,ERealmHonorCategory.Alpha, ERealmHonorSkills.Artisan_IncreaseChanceMasterpiece, "Master Crafter", "Increases chance to craft a Masterpiece by 1% per level"),
            new RealmHonorSkill(2, 5,ERealmHonorCategory.Alpha, ERealmHonorSkills.Huntsman_LootChance, "Roll of the Dice", "Increases loot drop chance by 1% per level"),

            new RealmHonorSkill(3, 5,ERealmHonorCategory.Alpha, ERealmHonorSkills.Huntsman_LootExamine, "X-ray Vision", "Unlocks the ability to see a mob's loot table (Level 3 = Red, Level 4 = Purp)"),
            new RealmHonorSkill(3, 5,ERealmHonorCategory.Alpha, ERealmHonorSkills.Artisan_CraftBuyIngredients, "Ez Buy", "Unlocks the ability to buy crafting ingredients with an unlimited max range"),

             


            /*
            new RealmHonorSkill(ERealmHonorSkills.Mobility_HorseSpeed, "Faster", $"Increases your Horse speed by 20%"),
            new RealmHonorSkill(ERealmHonorSkills.Mobility_ReleaseCity, "City", $"Unlocks the /release city command"),
            new RealmHonorSkill(ERealmHonorSkills.Mobility_GriffonRoutes, "Fly", $"Unlocks Griffon routes"),
            new RealmHonorSkill(ERealmHonorSkills.Mobility_TownTeleport, "Teleport", $"Unlock a teleport to a town of your choice"),

            new RealmHonorSkill(ERealmHonorSkills.Crafting_CraftingSpeed, "Speed", $"Unlock a teleport to a town of your choice"),
            new RealmHonorSkill(ERealmHonorSkills.Crafting_CraftSuccess, "Success", $"Increases the chance of successfully crafting an item"),
            new RealmHonorSkill(ERealmHonorSkills.Crafting_Masterpiece, "Masterpiece", $"Increases the chance of getting a masterpiece"),
            new RealmHonorSkill(ERealmHonorSkills.Crafting_GlowSkinPattern, "GlowSkinPattern,", $"Unlock the chance to obtain a glow or skin pattern from an item upon salvaging it ("),
        */};


    }
}
