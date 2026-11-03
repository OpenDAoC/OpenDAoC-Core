using DOL.Database;
using DOL.GS.API;
using System;

namespace DOL.GS.SalvageCalc
{
    public sealed class DarknessFallsSalvageCalculator
    {
        private const double DiamondUnitsMetal = 6.667;
        private const double DiamondUnitsWood = 15.556;
        private const double DiamondUnitsLeather = 15.556;
        private const double DiamondUnitsCloth = 23.333;

        private const double SapphireUnitsMetal = 2.233;
        private const double SapphireUnitsWood = 5.211;
        private const double SapphireUnitsLeather = 5.211;
        private const double SapphireUnitsCloth = 7.817;

        private const double EmeraldUnitsMetal = 1.050;
        private const double EmeraldUnitsWood = 2.450;
        private const double EmeraldUnitsLeather = 2.450;
        private const double EmeraldUnitsCloth = 3.675;

        public SalvageReturn GetSalvage(GamePlayer player, DbInventoryItem item)
        {
            if (item == null)
                return new SalvageReturn { Count = 0, MaterialType = 0, Material = "" };

            // 1 seal = 1 item.Price
            if (item.Price <= 0)
                return new SalvageReturn { Count = 0, MaterialType = 0, Material = "" };

            SalvageCalculator.Init();

            eRealm realm = player?.Realm ?? (eRealm)item.Realm;
            int materialOffset = realm switch
            {
                eRealm.Midgard => 10,
                eRealm.Hibernia => 20,
                _ => 0
            };

            var tierInfo = GetDarknessFallsTierInfo(item.Name);
            if (tierInfo.Tier < 0)
                return new SalvageReturn { Count = 0, MaterialType = 0, Material = "" };

            var matType = GetMaterialType(item);
            if (matType < 0)
                return new SalvageReturn { Count = 0, MaterialType = 0, Material = "" };

            string matId = matType switch
            {
                (int)ESalvageMaterialType.Metal => SalvageCalculator.MetalSalvageList[materialOffset + tierInfo.Tier],
                (int)ESalvageMaterialType.Wood => SalvageCalculator.WoodSalvageList[materialOffset + tierInfo.Tier],
                (int)ESalvageMaterialType.Leather => SalvageCalculator.LeatherSalvageList[materialOffset + tierInfo.Tier],
                (int)ESalvageMaterialType.Cloth => SalvageCalculator.ClothSalvageList[materialOffset + tierInfo.Tier],
                _ => string.Empty
            };

            if (string.IsNullOrEmpty(matId))
                return new SalvageReturn { Count = 0, MaterialType = 0, Material = "" };

            double unitsPerSeal = tierInfo.SealTier switch
            {
                DarknessFallsSealTier.Diamond => matType switch
                {
                    (int)ESalvageMaterialType.Metal => DiamondUnitsMetal,
                    (int)ESalvageMaterialType.Wood => DiamondUnitsWood,
                    (int)ESalvageMaterialType.Leather => DiamondUnitsLeather,
                    (int)ESalvageMaterialType.Cloth => DiamondUnitsCloth,
                    _ => 0
                },
                DarknessFallsSealTier.Sapphire => matType switch
                {
                    (int)ESalvageMaterialType.Metal => SapphireUnitsMetal,
                    (int)ESalvageMaterialType.Wood => SapphireUnitsWood,
                    (int)ESalvageMaterialType.Leather => SapphireUnitsLeather,
                    (int)ESalvageMaterialType.Cloth => SapphireUnitsCloth,
                    _ => 0
                },
                DarknessFallsSealTier.Emerald => matType switch
                {
                    (int)ESalvageMaterialType.Metal => EmeraldUnitsMetal,
                    (int)ESalvageMaterialType.Wood => EmeraldUnitsWood,
                    (int)ESalvageMaterialType.Leather => EmeraldUnitsLeather,
                    (int)ESalvageMaterialType.Cloth => EmeraldUnitsCloth,
                    _ => 0
                },
                _ => 0
            };

            if (unitsPerSeal <= 0)
                return new SalvageReturn { Count = 0, MaterialType = 0, Material = "" };

            // floor(seals * unitsPerSeal)
            int count = (int)Math.Floor(item.Price * unitsPerSeal);

            // Apply global salvage multiplier
            count = SalvageCalculator.ApplyGlobalSalvageYieldMultiplier(count, item.IsCrafted);

            // Use the same wear-based salvage progression as ordinary items.
            count = SalvageCalculator.ApplyWornSalvageBonus(count, GameInventoryItem.GetSalvageWornPercent(item));

            // Recovered merchant equipment must see combat before it returns its
            // normal DF salvage value. Purchased merchant equipment is unaffected.
            count = ApplyRecoveredUnusedPenalty(count, item);

            // Mirror existing behavior: avoid 0 for armor/weapons
            if (count <= 0 && (GlobalConstants.IsArmor(item.Object_Type) || GlobalConstants.IsWeapon(item.Object_Type)))
                count = 1;

            return new SalvageReturn
            {
                ID = matId,
                MaterialType = matType,
                Count = count,
                Tier = tierInfo.Tier,
                Level = item.Level,
                Skill = (tierInfo.Tier * 100) + 15,
                MSRP = 0, // not meaningful for DF seal scaling; keep 0 to avoid MSRP-based messaging
                Material = matId.Replace("_", " "),
            };
        }

        public static int ApplyRecoveredUnusedPenalty(int normalCount, DbInventoryItem item)
        {
            if (normalCount <= 0 || !DarknessFallsMerchantDropService.IsRecoveredDrop(item))
                return normalCount;

            if (GameInventoryItem.GetSalvageWornPercent(item) > 0)
                return normalCount;

            return Math.Max(1, (int)Math.Floor(normalCount * 0.25));
        }

        private static int GetMaterialType(DbInventoryItem item)
        {
            // Decide which raw material “bucket” this item should salvage into.
            // If you later want DF to ALWAYS salvage into metal, change this to always return Metal.

            int objectType = item.Object_Type;
            int itemType = item.Item_Type;

            if (GlobalConstants.IsWeapon(objectType) || (eObjectType)objectType == eObjectType.Shield || objectType == 42)
                return (int)ESalvageMaterialType.Metal;

            // Armor: use object type to infer base material family
            return objectType switch
            {
                32 => (int)ESalvageMaterialType.Cloth,   // Cloth
                33 => (int)ESalvageMaterialType.Leather, // Leather
                34 => (int)ESalvageMaterialType.Leather, // Studded (treat as leather family)
                35 => (int)ESalvageMaterialType.Metal,   // Chain
                36 => (int)ESalvageMaterialType.Metal,   // Plate
                37 => (int)ESalvageMaterialType.Leather, // Reinforced (treat as leather family)
                38 => (int)ESalvageMaterialType.Metal,   // Scale
                41 when itemType == (int)eInventorySlot.Cloak => (int)ESalvageMaterialType.Cloth,
                _ => -1
            };
        }

        private static (int Tier, DarknessFallsSealTier SealTier) GetDarknessFallsTierInfo(string? itemName)
        {
            if (string.IsNullOrWhiteSpace(itemName))
                return (-1, DarknessFallsSealTier.Unknown);

            if (itemName.StartsWith(DarknessFallsMerchantDropService.RecoveredItemPrefix, StringComparison.OrdinalIgnoreCase))
                itemName = itemName[DarknessFallsMerchantDropService.RecoveredItemPrefix.Length..];

            if (itemName.StartsWith("Exceptional", StringComparison.OrdinalIgnoreCase))
            {
                // Emerald seals => Tier 6 mats
                return (6, DarknessFallsSealTier.Emerald);
            }

            if (itemName.StartsWith("Superior", StringComparison.OrdinalIgnoreCase))
            {
                // Sapphire seals => Tier 7 mats
                return (7, DarknessFallsSealTier.Sapphire);
            }

            if (itemName.StartsWith("Exquisite", StringComparison.OrdinalIgnoreCase))
            {
                // Diamond seals => Tier 7 mats
                return (7, DarknessFallsSealTier.Diamond);
            }

            return (-1, DarknessFallsSealTier.Unknown);
        }

        private enum DarknessFallsSealTier
        {
            Unknown = 0,
            Emerald = 1,
            Sapphire = 2,
            Diamond = 3
        }
    }
}
