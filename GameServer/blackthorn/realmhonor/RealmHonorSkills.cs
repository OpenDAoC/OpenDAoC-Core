using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GameServer.blackthorn.realmhonor
{
    public enum ERealmHonorSkills
    {
        None = 0,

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
        Collecting_ItemTypePreference = 603,
    }
    public class RealmHonorSkill
    {
        public RealmHonorSkill(ERealmHonorSkills type, string name, string description)
        {
            Type = type;
            Name = name;
            Description = description;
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
            new RealmHonorSkill(ERealmHonorSkills.Mobility_HorseSpeed, "Faster", $"Increases your Horse speed by 20%"),
            new RealmHonorSkill(ERealmHonorSkills.Mobility_ReleaseCity, "City", $"Unlocks the /release city command"),
            new RealmHonorSkill(ERealmHonorSkills.Mobility_GriffonRoutes, "Fly", $"Unlocks Griffon routes"),
            new RealmHonorSkill(ERealmHonorSkills.Mobility_TownTeleport, "Teleport", $"Unlock a teleport to a town of your choice"),

            new RealmHonorSkill(ERealmHonorSkills.Crafting_CraftingSpeed, "Speed", $"Unlock a teleport to a town of your choice"),
            new RealmHonorSkill(ERealmHonorSkills.Crafting_CraftSuccess, "Success", $"Increases the chance of successfully crafting an item"),
            new RealmHonorSkill(ERealmHonorSkills.Crafting_Masterpiece, "Masterpiece", $"Increases the chance of getting a masterpiece"),
            new RealmHonorSkill(ERealmHonorSkills.Crafting_GlowSkinPattern, "GlowSkinPattern,", $"Unlock the chance to obtain a glow or skin pattern from an item upon salvaging it ("),
        };
    }
}
