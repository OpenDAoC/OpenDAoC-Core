using System.Collections.Generic;
using System.IO;
using System.Linq;
using System;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Services;
using DOL.GS.Spells;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    public class PatternRequestDto
    {
        public string patternObjectId { get; set; }
        public string targetObjectId { get; set; }
        public int selectedModelId { get; set; }
        public int selectedEffectId { get; set; }
    }

    public class PatternPreviewVisualRequestDto
    {
        public string targetObjectId { get; set; }
        public int modelId { get; set; }
        public int effectId { get; set; }

        /// <summary>Armor extension to preview with the model; null leaves the item's own in place.</summary>
        public byte? extension { get; set; }
    }

    public class PatternGlowOptionDto
    {
        public int id { get; set; }
        public string name { get; set; }
        public int effect { get; set; }
        public bool canApply { get; set; }
        public string failureReason { get; set; }
    }

    internal static class PatternInventoryHelper
    {
        internal static bool IsPatternItem(DbInventoryItem item)
        {
            return item is BlackthornPattern
                || string.Equals(item?.PackageID, "BTPatterns", StringComparison.OrdinalIgnoreCase);
        }

        internal static List<DbInventoryItem> GetPatternSourceItems(GamePlayer player)
        {
            return player.Inventory
                .GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                .Where(item => item.OwnerID == player.InternalID)
                .ToList();
        }

        internal static List<DbInventoryItem> GetPatternTargetItems(GamePlayer player)
        {
            return player.Inventory
                .GetItemRange(eInventorySlot.MinEquipable, eInventorySlot.MaxEquipable)
                .Concat(player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                .Where(item => item.OwnerID == player.InternalID)
                .Where(item => !IsPatternItem(item))
                .ToList();
        }

        internal static bool IsEquippedItem(DbInventoryItem item)
        {
            return item?.SlotPosition >= (int)eInventorySlot.MinEquipable
                && item.SlotPosition <= (int)eInventorySlot.MaxEquipable;
        }

        internal static eInventorySlot GetReplacementSlot(DbInventoryItem targetItem)
        {
            return IsEquippedItem(targetItem)
                ? (eInventorySlot)targetItem.SlotPosition
                : eInventorySlot.FirstEmptyBackpack;
        }

        internal static eInventorySlot GetVisualPreviewSlot(DbInventoryItem targetItem)
        {
            return IsEquippedItem(targetItem)
                ? (eInventorySlot)targetItem.SlotPosition
                : (eInventorySlot)targetItem.Item_Type;
        }
    }

    internal static class PatternApplicationPreflight
    {
        internal static bool RequiresEmptyBackpackSlot(BlackthornPattern pattern, DbInventoryItem targetItem)
        {
            if (pattern == null || targetItem == null)
                return false;

            // Recharge changes the existing item in place; it never creates a replacement.
            if (pattern is BlackthornRecharge)
                return false;

            if (pattern is BlackthornPattern_Skin or BlackthornPattern_Glow)
                return !PatternInventoryHelper.IsEquippedItem(targetItem);

            return pattern.Id_nb?.Contains("ethereal", StringComparison.OrdinalIgnoreCase) != true;
        }

        internal static bool CanApply(GamePlayer player, BlackthornPattern pattern, DbInventoryItem targetItem, out string failureCode, out string failureReason)
        {
            failureCode = null;
            failureReason = null;

            if (!RequiresEmptyBackpackSlot(pattern, targetItem))
                return true;

            if (player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) != eInventorySlot.Invalid)
                return true;

            failureCode = "inventory_full";
            failureReason = "You need one empty backpack slot to apply this pattern.";
            return false;
        }
    }

    [APIRoute(APIMethod.POST, "/patterns/preview", "Preview pattern-compatible items")]
    public class PatternPreviewRoute : InGameRouteHandler
    {
        private static string GetEffectDescription(BlackthornPattern pattern)
        {
            if (pattern is BlackthornRecharge)
                return $"Restores charges on a compatible item. This stone has {pattern.Charges} use{(pattern.Charges == 1 ? "" : "s")} remaining.";

            if (pattern is BlackthornPattern_Speed)
                return "Changes a compatible weapon or shield speed to the value carried by this pattern.";

            if (pattern is BlackthornPattern_ExtractedSkin extractedSkin)
                return $"Applies the appearance of {extractedSkin.SourceItemName} to a compatible item while preserving that item's stats.";

            if (pattern is BlackthornPattern_Skin)
                return "Applies this visual skin to a compatible item while preserving the target item's stats.";

            if (pattern is BlackthornPattern_Glow)
                return "Adds this visual glow effect to a compatible weapon or shield.";

            if (pattern is BlackthornPattern_Masterpiece)
                return "Raises a compatible item to 100% quality.";

            if (pattern is BlackthornPattern_Level51)
                return "Upgrades a level 50 item to level 51 and recalculates its DPS or AF.";

            if (pattern is BlackthornPattern_Level50)
                return "Upgrades a level 49 item to level 50 and recalculates its DPS or AF.";

            if (pattern is BlackthornPattern_Amplification)
            {
                Spell patternSpell = SkillBase.GetSpellByID(pattern.SpellID);
                bool isRare = pattern.Name?.Contains("rare", StringComparison.OrdinalIgnoreCase) == true;
                if (patternSpell != null)
                {
                    return isRare
                        ? $"Improves a matching {patternSpell.SpellType} proc or charge by at least +1 value, with a chance at +2 or +3 value and a one-time proc/charge bonus."
                        : $"Improves a matching {patternSpell.SpellType} proc or charge by +1 value, up to one tier from that item's original value.";
                }

                return "Improves a matching proc or charge on a compatible item.";
            }

            return "Applies this pattern's modification to a compatible item.";
        }

        private static string GetUpgradePreviewDescription(BlackthornPattern pattern, DbInventoryItem selectedTarget)
        {
            if (pattern is not BlackthornPattern_Amplification || selectedTarget == null)
                return null;

            Spell patternSpell = SkillBase.GetSpellByID(pattern.SpellID);
            if (patternSpell == null || !pattern.CanApplyToItem(selectedTarget, out _))
                return null;

            bool isRare = pattern.Name?.Contains("rare", StringComparison.OrdinalIgnoreCase) == true;
            Spell procSpell = selectedTarget.ProcSpellID != 0 ? SkillBase.GetSpellByID(selectedTarget.ProcSpellID) : null;
            Spell chargeSpell = selectedTarget.SpellID != 0 && selectedTarget.MaxCharges > 0 ? SkillBase.GetSpellByID(selectedTarget.SpellID) : null;
            List<string> parts = new List<string>();

            AddAmplificationPreviewPart(parts, selectedTarget, BlackthornPatternHelper.AmplificationEffectSlot.Proc, "Proc", procSpell, patternSpell.SpellType, isRare);
            AddAmplificationPreviewPart(parts, selectedTarget, BlackthornPatternHelper.AmplificationEffectSlot.Charge, "Charge", chargeSpell, patternSpell.SpellType, isRare);

            if (isRare && procSpell?.SpellType == patternSpell.SpellType && !BlackthornPatternHelper.HasRareAmplificationProcChanceBonus(selectedTarget))
            {
                byte oldProcChance = selectedTarget.ProcChance > 0 ? selectedTarget.ProcChance : (byte)10;
                byte newProcChance = BlackthornPatternHelper.GetRareAmplificationProcChance(selectedTarget.ProcChance);
                parts.Add($"proc chance {oldProcChance}% -> {newProcChance}%");
            }

            if (isRare && chargeSpell?.SpellType == patternSpell.SpellType && !BlackthornPatternHelper.HasRareAmplificationChargeBonus(selectedTarget))
            {
                int newMaxCharges = BlackthornPatternHelper.GetRareAmplificationMaxCharges(selectedTarget.MaxCharges);
                parts.Add($"charges {selectedTarget.MaxCharges} -> {newMaxCharges}");
            }

            return parts.Count > 0
                ? $"Selected item: {string.Join("; ", parts)}."
                : null;
        }

        private static void AddAmplificationPreviewPart(
            List<string> parts,
            DbInventoryItem selectedTarget,
            BlackthornPatternHelper.AmplificationEffectSlot slot,
            string effectName,
            Spell spell,
            eSpellType patternSpellType,
            bool isRare)
        {
            if (spell == null || spell.SpellType != patternSpellType)
                return;

            if (!BlackthornPatternHelper.TryGetAmplificationPreviewValues(
                    selectedTarget,
                    slot,
                    spell,
                    isRare,
                    out double currentValue,
                    out double guaranteedValue,
                    out double rarePlusTwoValue,
                    out double rarePlusThreeValue))
            {
                return;
            }

            string valueText = $"{effectName.ToLowerInvariant()} value {BlackthornPatternHelper.FormatAmplificationValue(currentValue)} -> {BlackthornPatternHelper.FormatAmplificationValue(guaranteedValue)}";
            List<string> luckyValues = new List<string>();
            if (rarePlusTwoValue > 0)
                luckyValues.Add($"25%: {BlackthornPatternHelper.FormatAmplificationValue(rarePlusTwoValue)}");
            if (rarePlusThreeValue > 0)
                luckyValues.Add($"10%: {BlackthornPatternHelper.FormatAmplificationValue(rarePlusThreeValue)}");
            if (luckyValues.Count > 0)
                valueText += $" ({string.Join(", ", luckyValues)})";

            parts.Add(valueText);
        }

        private static bool IsAllowedSkinRarity(string patternName, int vendorPrice)
        {
            string loweredName = patternName.ToLowerInvariant();

            if (loweredName.Contains("common"))
                return vendorPrice == 1;

            if (loweredName.Contains("rare"))
                return vendorPrice is 1 or 2;

            if (loweredName.Contains("exceptional"))
                return vendorPrice is 1 or 2 or 4 or 6;

            if (loweredName.Contains("legendary"))
                return vendorPrice is 1 or 2 or 4 or 5 or 6;

            return false;
        }

        private static bool RequiresDamageType(DbInventoryItem item)
        {
            return item.Item_Type != Slot.RANGED
                && item.Item_Type != (int)eInventorySlot.DistanceWeapon
                && item.Object_Type != (int)eObjectType.Instrument;
        }

        private static bool SkinOptionMatchesTarget(DbSkinVendorItem option, DbInventoryItem targetItem)
        {
            if (option == null || targetItem == null)
                return false;

            // Shortbows have no eObjectType.Fired entries in the skin catalog. Use the
            // realm-specific bow entries, matching the fallback used by the reskin vendor.
            if (targetItem.Item_Type == (int)eInventorySlot.DistanceWeapon
                && targetItem.Object_Type == (int)eObjectType.Fired)
            {
                return option.ObjectType is (int)eObjectType.Longbow
                    or (int)eObjectType.RecurveBow
                    or (int)eObjectType.CompositeBow;
            }

            return option.ObjectType == targetItem.Object_Type;
        }

        internal static List<DbSkinVendorItem> GetSkinOptions(GamePlayer player, BlackthornPattern_Skin pattern, DbInventoryItem targetItem)
        {
            if (player == null || pattern == null || targetItem == null)
                return new List<DbSkinVendorItem>();

            // An extracted skin is not a catalog entry: it offers the one appearance it was cut from
            // and nothing else, so none of the vendor filtering below applies to it.
            if (pattern is BlackthornPattern_ExtractedSkin extracted)
            {
                return new List<DbSkinVendorItem>
                {
                    new DbSkinVendorItem(
                        extracted.Name,
                        extracted.CapturedModel,
                        extracted.Item_Type,
                        0, 0, 0, 0, 0, 0,
                        extracted.Realm,
                        (int) eCharacterClass.Unknown,
                        extracted.Object_Type,
                        extracted.Type_Damage,
                        0)
                };
            }

            int playerRealm = (int)player.Realm;
            int noneRealm = (int)eRealm.None;
            int characterClassUnknown = (int)eCharacterClass.Unknown;
            int playerClass = (int)(eCharacterClass)player.CharacterClass.ID;
            int playerRealmRank = (int)System.Math.Floor((player.RealmLevel + 10.0) / 10.0);
            int accountRealmRank = player.GetAchievementProgress(AchievementUtils.AchievementNames.Realm_Rank);
            int playerDragonKills = player.GetAchievementProgress(AchievementUtils.AchievementNames.Dragon_Kills);
            int playerOrbs = player.GetAchievementProgress(AchievementUtils.AchievementNames.Orbs_Earned);
            int epicBossPlayerKills = player.GetAchievementProgress(AchievementUtils.AchievementNames.Epic_Boss_Kills);
            int masteredCrafts = player.GetAchievementProgress(AchievementUtils.AchievementNames.Mastered_Crafts);
            bool isGm = player.Client?.Account?.PrivLevel != 1;

            return new AchievementReskinVendor.VendorItemService()
                .createVendorItems()
                .Where(option => option.Price != 2500 && option.Price != 7)
                .Where(option => IsAllowedSkinRarity(pattern.Name, option.Price))
                .Where(option => SkinOptionMatchesTarget(option, targetItem))
                .Where(option => targetItem.Item_Type is Slot.RIGHTHAND or Slot.LEFTHAND
                    ? option.ItemType == targetItem.Item_Type || option.ItemType == Slot.RIGHTHAND
                    : option.ItemType == targetItem.Item_Type)
                .Where(option => option.Realm == playerRealm || option.Realm == noneRealm)
                .Where(option => option.CharacterClass == playerClass || option.CharacterClass == characterClassUnknown)
                .Where(option => !RequiresDamageType(targetItem) || option.DamageType == targetItem.Type_Damage)
                .Where(option => isGm
                    || option.PlayerRealmRank <= playerRealmRank
                    && option.AccountRealmRank <= accountRealmRank
                    && option.Orbs <= playerOrbs
                    && option.Drake <= playerDragonKills
                    && option.EpicBossKills <= epicBossPlayerKills
                    && option.MasteredCrafts <= masteredCrafts)
                .GroupBy(option => option.ModelID)
                .Select(group => group.OrderBy(option => option.Price).First())
                .OrderBy(option => option.Price)
                .ThenBy(option => option.Name)
                .ToList();
        }

        private static readonly Dictionary<int, string> GlowNames = new Dictionary<int, string>
        {
            { 1, "longsword - propane-style flame" },
            { 2, "longsword - regular flame" },
            { 3, "longsword - orange flame" },
            { 4, "longsword - rising flame" },
            { 5, "longsword - flame with smoke" },
            { 6, "longsword - flame with sparks" },
            { 7, "longsword - hot glow" },
            { 8, "longsword - hot aura" },
            { 9, "longsword - blue aura" },
            { 10, "longsword - hot blue glow" },
            { 11, "longsword - hot gold glow" },
            { 12, "longsword - hot red glow" },
            { 13, "longsword - red aura" },
            { 14, "longsword - cold aura with sparkles" },
            { 15, "longsword - cold aura with vapor" },
            { 16, "longsword - hilt wavering blue beam" },
            { 17, "longsword - hilt wavering green beam" },
            { 18, "longsword - hilt wavering red beam" },
            { 19, "longsword - hilt red/blue beam" },
            { 20, "longsword - hilt purple beam" },
            { 21, "gr sword - yellow flames" },
            { 22, "gr sword - orange flames" },
            { 23, "gr sword - fire with smoke" },
            { 24, "gr sword - fire with sparks" },
            { 25, "gr - blue glow with sparkles" },
            { 26, "gr - blue aura with cold vapor" },
            { 27, "gr - icy blue glow" },
            { 28, "gr - red aura" },
            { 29, "gr - strong crimson glow" },
            { 30, "gr - white core red glow" },
            { 31, "gr - silvery/white glow" },
            { 32, "gr - gold/yellow glow" },
            { 33, "gr - hot green glow" },
            { 34, "hammer - red aura" },
            { 35, "hammer - fiery glow" },
            { 36, "hammer - more intense fiery glow" },
            { 37, "hammer - flaming" },
            { 38, "hammer - torchlike flaming" },
            { 39, "hammer - silvery glow" },
            { 40, "hammer - purple glow" },
            { 41, "hammer - blue aura" },
            { 42, "hammer - blue glow" },
            { 43, "hammer - arcs from head to handle" },
            { 44, "crush - arcing halo" },
            { 45, "crush - center arcing" },
            { 46, "crush - smaller arcing halo" },
            { 47, "crush - hot orange core glow" },
            { 48, "crush - orange aura" },
            { 49, "crush - subtle aura with sparks" },
            { 50, "crush - yellow flame" },
            { 51, "crush - mana flame" },
            { 52, "crush - hot green glow" },
            { 53, "crush - hot red glow" },
            { 54, "crush - hot purple glow" },
            { 55, "crush - cold vapor" },
            { 56, "axe - basic flame" },
            { 57, "axe - orange flame" },
            { 58, "axe - slow orange flame with sparks" },
            { 59, "axe - fiery/trailing flame" },
            { 60, "axe - cold vapor" },
            { 61, "axe - blue aura with twinkles" },
            { 62, "axe - hot green glow" },
            { 63, "axe - hot blue glow" },
            { 64, "axe - hot cyan glow" },
            { 65, "axe - hot purple glow" },
            { 66, "axe - blue->purple->orange glow" },
            { 67, "shortsword - propane flame" },
            { 68, "shortsword - orange flame with sparks" },
            { 69, "shortsword - blue aura with twinkles" },
            { 70, "shortsword - green cloud with bubbles" },
            { 71, "shortsword - red aura with blood bubbles" },
            { 72, "shortsword - evil green glow" },
            { 73, "shortsword - black glow" },
            { 74, "battlespear - cold with twinkles" },
            { 75, "battlespear - evil green aura" },
            { 76, "battlespear - evil red aura" },
            { 77, "battlespear - flaming" },
            { 78, "battlespear - hot gold glow" },
            { 79, "battlespear - hot fire glow" },
            { 80, "battlespear - red aura" },
            { 81, "lugged spear - blue glow" },
            { 82, "lugged spear - hot blue glow" },
            { 83, "lugged spear - cold with twinkles" },
            { 84, "lugged spear - electric arcing" },
            { 85, "lugged spear - hot yellow flame" },
            { 86, "lugged spear - orange flame with sparks" },
            { 87, "lugged spear - orange to purple flame" },
            { 88, "lugged spear - hot purple flame" },
            { 89, "lugged spear - silvery glow" },
            { 90, "staff - blue glow" },
            { 91, "staff - blue glow with twinkles" },
            { 92, "staff - gold glow" },
            { 93, "staff - gold glow with twinkles" },
            { 94, "staff - faint red glow" }
        };

        internal static List<PatternGlowOptionDto> GetGlowOptions(BlackthornPattern_Glow pattern, DbInventoryItem targetItem)
        {
            if (pattern == null || targetItem == null || !pattern.CanApplyToItem(targetItem, out _))
                return new List<PatternGlowOptionDto>();

            EffectNPC effectNpc = new EffectNPC();
            if (!effectNpc.PatternDictionary.TryGetValue(pattern.Name.ToLowerInvariant(), out int[] glowIds))
                return new List<PatternGlowOptionDto>();

            return glowIds
                .Where(glowId => glowId > 0)
                .Distinct()
                .Select(glowId => new PatternGlowOptionDto
                {
                    id = glowId,
                    name = GlowNames.TryGetValue(glowId, out string glowName) ? glowName : $"Glow {glowId}",
                    effect = glowId,
                    canApply = CanApplyGlowToItem(targetItem, glowId, out string failureReason),
                    failureReason = failureReason
                })
                .ToList();
        }

        internal static bool CanApplyGlowToItem(DbInventoryItem item, int glowId, out string failureReason)
        {
            failureReason = string.Empty;

            if (item == null)
            {
                failureReason = "No target item selected.";
                return false;
            }

            int weaponType = item.Object_Type;
            int slot = item.Item_Type;
            int model = item.Model;
            int damageType = item.Type_Damage;
            bool isSpecialSpearModel = model is 332 or 657 or 934 or 936 or 937 or 3819;

            bool allowed = (weaponType, slot, damageType) switch
            {
                ((int)eObjectType.TwoHandedWeapon, _, (int)eDamageType.Slash) when model != 847 && model != 9 && model != 72 && model != 73 && model != 845 && model != 2110 && model != 645
                    => IsLinearGlow(glowId) || IsCompactGlow(glowId) || IsShortGlow(glowId),
                ((int)eObjectType.LargeWeapons, _, (int)eDamageType.Slash)
                    => IsLinearGlow(glowId) || IsCompactGlow(glowId) || IsShortGlow(glowId),
                ((int)eObjectType.Sword, _, _)
                    => IsLinearGlow(glowId) || IsCompactGlow(glowId) || IsShortGlow(glowId),
                ((int)eObjectType.ThrustWeapon, (int)eInventorySlot.RightHandWeapon, _)
                    => IsLinearGlow(glowId) || IsCompactGlow(glowId) || IsShortGlow(glowId),
                ((int)eObjectType.Piercing, (int)eInventorySlot.RightHandWeapon, _)
                    => IsLinearGlow(glowId) || IsCompactGlow(glowId) || IsShortGlow(glowId),
                ((int)eObjectType.Blades, (int)eInventorySlot.RightHandWeapon, _)
                    => IsLinearGlow(glowId) || IsCompactGlow(glowId) || IsShortGlow(glowId),
                ((int)eObjectType.SlashingWeapon, (int)eInventorySlot.RightHandWeapon, _) when model != 2
                    => IsLinearGlow(glowId) || IsCompactGlow(glowId) || IsShortGlow(glowId),

                ((int)eObjectType.Blunt, _, _) => IsHammerGlow(glowId) || IsCrushGlow(glowId) || IsAxeGlow(glowId),
                ((int)eObjectType.CrushingWeapon, _, _) => IsHammerGlow(glowId) || IsCrushGlow(glowId) || IsAxeGlow(glowId),
                ((int)eObjectType.Hammer, _, _) => IsHammerGlow(glowId) || IsCrushGlow(glowId) || IsAxeGlow(glowId),
                ((int)eObjectType.CompositeBow, _, _) => IsHammerGlow(glowId) || IsCrushGlow(glowId) || IsAxeGlow(glowId),
                ((int)eObjectType.RecurveBow, _, _) => IsHammerGlow(glowId) || IsCrushGlow(glowId) || IsAxeGlow(glowId),
                ((int)eObjectType.Axe, _, _) => IsHammerGlow(glowId) || IsCrushGlow(glowId) || IsAxeGlow(glowId),
                ((int)eObjectType.LeftAxe, _, _) => IsHammerGlow(glowId) || IsCrushGlow(glowId) || IsAxeGlow(glowId),
                ((int)eObjectType.HandToHand, _, _) => IsHammerGlow(glowId) || IsCrushGlow(glowId) || IsAxeGlow(glowId),
                ((int)eObjectType.Longbow, _, _) => IsHammerGlow(glowId) || IsCrushGlow(glowId) || IsAxeGlow(glowId),
                ((int)eObjectType.TwoHandedWeapon, _, (int)eDamageType.Thrust) => IsHammerGlow(glowId) || IsCrushGlow(glowId) || IsAxeGlow(glowId),
                ((int)eObjectType.TwoHandedWeapon, _, (int)eDamageType.Slash) when model is 845 or 9 or 72 or 73 or 2110 => IsHammerGlow(glowId) || IsCrushGlow(glowId) || IsAxeGlow(glowId),
                (_, _, _) when model == 2 => IsHammerGlow(glowId) || IsCrushGlow(glowId) || IsAxeGlow(glowId),

                ((int)eObjectType.Scythe, _, _) => IsHammerGlow(glowId) || IsCrushGlow(glowId) || IsAxeGlow(glowId) || IsStaffGlow(glowId),
                ((int)eObjectType.Flexible, _, _) => IsFlexibleGlow(glowId),
                (_, _, _) when model == 453 => IsFlexibleGlow(glowId),
                ((int)eObjectType.Shield, _, _) => IsCrushGlow(glowId),
                ((int)eObjectType.Staff, _, _) => IsStaffWeaponGlow(glowId),

                ((int)eObjectType.Piercing, (int)eInventorySlot.LeftHandWeapon, _) => IsCompactGlow(glowId) || IsShortGlow(glowId),
                ((int)eObjectType.ThrustWeapon, (int)eInventorySlot.LeftHandWeapon, _) => IsCompactGlow(glowId) || IsShortGlow(glowId),
                ((int)eObjectType.Blades, (int)eInventorySlot.LeftHandWeapon, _) => IsCompactGlow(glowId) || IsShortGlow(glowId),
                ((int)eObjectType.SlashingWeapon, (int)eInventorySlot.LeftHandWeapon, _) => IsCompactGlow(glowId) || IsShortGlow(glowId),
                (_, _, _) when model is 847 or 645 or 639 => IsCompactGlow(glowId) || IsShortGlow(glowId),

                ((int)eObjectType.Spear, _, _) when model != 3659 && model != 3819 && model != 657 && model != 332
                    => IsCompactSpearGlow(glowId) || IsShortGlow(glowId) || IsStaffGlow(glowId),
                ((int)eObjectType.CelticSpear, _, _) when model != 3659 && model != 3819 && model != 934 && model != 936 && model != 937
                    => IsCompactSpearGlow(glowId) || IsShortGlow(glowId) || IsStaffGlow(glowId),
                ((int)eObjectType.PolearmWeapon, _, _) when model != 874
                    => IsCompactSpearGlow(glowId) || IsShortGlow(glowId) || IsStaffGlow(glowId),
                (_, _, _) when model == 3659
                    => IsLinearSpearGlow(glowId) || IsCompactSpearGlow(glowId) || IsShortGlow(glowId) || IsStaffGlow(glowId),
                (_, _, _) when isSpecialSpearModel
                    => IsLinearGlow(glowId) || IsCompactSpearGlow(glowId) || IsShortGlow(glowId) || IsStaffGlow(glowId),
                _ => false
            };

            if (!allowed)
                failureReason = "This glow shape is for a different weapon type.";

            return allowed;
        }

        private static bool IsLinearGlow(int glowId) => glowId is >= 1 and <= 33;
        private static bool IsLinearSpearGlow(int glowId) => glowId is >= 1 and <= 15 or >= 21 and <= 33;
        private static bool IsCompactGlow(int glowId) => glowId is >= 43 and <= 55;
        private static bool IsCompactSpearGlow(int glowId) => glowId is >= 43 and <= 55 or 58 or 59;
        private static bool IsShortGlow(int glowId) => glowId is >= 67 and <= 89;
        private static bool IsHammerGlow(int glowId) => glowId is >= 34 and <= 43;
        private static bool IsCrushGlow(int glowId) => glowId is >= 44 and <= 55;
        private static bool IsAxeGlow(int glowId) => glowId is >= 56 and <= 66;
        private static bool IsStaffGlow(int glowId) => glowId is >= 90 and <= 94;
        private static bool IsFlexibleGlow(int glowId) => glowId is 34 or 35 or 38 or 41 or >= 44 and <= 55 or >= 57 and <= 60;
        private static bool IsStaffWeaponGlow(int glowId) => glowId is 34 or 35 or 38 or 41 or 43 or >= 44 and <= 55 or >= 57 and <= 60 or >= 90 and <= 94;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null) return;

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();
            PatternRequestDto dto = JsonConvert.DeserializeObject<PatternRequestDto>(body);

            if (string.IsNullOrWhiteSpace(dto?.patternObjectId))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "missing pattern" });
                return;
            }

            var responseCompletionSource = new TaskCompletionSource<object>();
            GameLoopService.Instance.Post(static state =>
            {
                var (player, responseCompletionSource, patternObjectId, patternRequestTargetObjectId) = state;
                List<DbInventoryItem> backpackItems = PatternInventoryHelper.GetPatternSourceItems(player);
                List<DbInventoryItem> targetItems = PatternInventoryHelper.GetPatternTargetItems(player);

                BlackthornPattern pattern = backpackItems
                    .FirstOrDefault(item => item.ObjectId == patternObjectId) as BlackthornPattern;

                if (pattern == null)
                {
                    responseCompletionSource.SetResult(new { success = false, error = "pattern not found" });
                    return;
                }

                bool usableByPlayer = pattern.CanBeUsedBy(player, out string usageFailureReason);

                var itemCompatibility = targetItems
                    .Where(item => item.ObjectId != pattern.ObjectId)
                    .Where(item => item.Item_Type >= (int)eInventorySlot.MinEquipable && item.Item_Type <= (int)eInventorySlot.MaxEquipable)
                    .Select(item =>
                    {
                        bool itemCompatible = pattern.CanApplyToItem(item, out string itemFailureReason);
                        bool canApply = usableByPlayer && itemCompatible;
                        string failureReason = usableByPlayer ? itemFailureReason : usageFailureReason;
                        return new
                        {
                            sourceItem = item,
                            item = new AppInventoryItem(item)
                            {
                                slot = item.SlotPosition
                            },
                            canApply,
                            failureReason
                        };
                    })
                    .ToList();

                DbInventoryItem selectedTarget = !string.IsNullOrWhiteSpace(patternRequestTargetObjectId)
                    ? targetItems.FirstOrDefault(item => item.ObjectId == patternRequestTargetObjectId)
                    : itemCompatibility.FirstOrDefault(item => item.canApply)?.sourceItem;

                // No options for a pattern the player cannot use: an option is what the window
                // previews on the character, and a look the player can never apply is not theirs
                // to try on.
                var skinOptions = usableByPlayer && pattern is BlackthornPattern_Skin skinPattern && selectedTarget != null && skinPattern.CanApplyToItem(selectedTarget, out _)
                    ? GetSkinOptions(player, skinPattern, selectedTarget)
                        .Select(option => new
                        {
                            id = option.SkinVendorItemID,
                            name = option.Name,
                            model = option.ModelID,
                            rarity = option.Price,
                            objectType = option.ObjectType,
                            itemType = option.ItemType,
                            damageType = option.DamageType,
                            // Only an extracted skin brings an extension with it; a catalog skin
                            // previews and applies with the target's own.
                            extension = pattern is BlackthornPattern_ExtractedSkin extractedSkin ? extractedSkin.CapturedExtension : (byte?) null
                        })
                        .ToList()
                    : null;
                var glowOptions = usableByPlayer && pattern is BlackthornPattern_Glow glowPattern && selectedTarget != null && glowPattern.CanApplyToItem(selectedTarget, out _)
                    ? GetGlowOptions(glowPattern, selectedTarget)
                    : null;

                bool compatible = usableByPlayer && selectedTarget != null && pattern.CanApplyToItem(selectedTarget, out _);
                string applicationFailureCode = null;
                string applicationFailureReason = null;
                bool applicationReady = compatible
                    && PatternApplicationPreflight.CanApply(player, pattern, selectedTarget, out applicationFailureCode, out applicationFailureReason);

                if (!usableByPlayer)
                    applicationFailureReason ??= usageFailureReason;

                // The class lock an extracted skin would leave on the item. The window asks the
                // player to accept it before applying, since it is easy to miss that a reskin
                // narrows who can wear the result.
                List<string> addedClassRestriction = compatible && pattern is BlackthornPattern_ExtractedSkin extractedSkinPattern
                    ? extractedSkinPattern.GetAddedClassRestriction(selectedTarget)
                    : null;

                responseCompletionSource.SetResult(new
                {
                    success = true,
                    pattern = new AppInventoryItem(pattern)
                    {
                        slot = pattern.SlotPosition
                    },
                    effectDescription = GetEffectDescription(pattern),
                    upgradePreviewDescription = GetUpgradePreviewDescription(pattern, selectedTarget),
                    compatibilityDescription = pattern.GetCompatibilityDescription(),
                    compatible,
                    applicationReady,
                    applicationFailureCode,
                    applicationFailureReason,
                    requiresEmptyBackpackSlot = selectedTarget != null && PatternApplicationPreflight.RequiresEmptyBackpackSlot(pattern, selectedTarget),
                    addedClassRestriction,
                    skinOptions,
                    glowOptions,
                    items = itemCompatibility.Select(item => new
                    {
                        item.item,
                        item.canApply,
                        item.failureReason
                    })
                });
            }, (Player, responseCompletionSource, dto.patternObjectId, patternRequestTargetObjectId: dto.targetObjectId));

            await c.Response.WriteAsJsonAsync(await responseCompletionSource.Task);
            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/patterns/apply", "Apply a pattern to a backpack item")]
    public class PatternApplyRoute : InGameRouteHandler
    {
        /// <summary>
        /// Armor renders as a model plus an extension, so a skin cut from a real piece of armor has
        /// to bring its extension along or it lands as the wrong variant of the right model. A
        /// catalog skin has no extension of its own and leaves the target's alone, as it always has.
        /// </summary>
        private static DbInventoryItem CreateSkinnedItem(DbInventoryItem sourceItem, int modelId, byte? extension = null, string allowedClasses = null)
        {
            DbItemUnique unique = new DbItemUnique(sourceItem.Template);
            BlackthornPatternItemCopyHelper.CopyItemProperties(sourceItem, unique);
            unique.Model = modelId;

            if (extension.HasValue)
                unique.Extension = extension.Value;

            // A restricted appearance restricts the item it lands on, so the reskin cannot be a way
            // around a class lock the original wearer was held to.
            if (allowedClasses != null)
                unique.AllowedClasses = allowedClasses;

            DbInventoryItem newInventoryItem = GameInventoryItem.Create(unique);
            newInventoryItem.IsCrafted = sourceItem.IsCrafted;
            newInventoryItem.Creator = sourceItem.Creator;
            newInventoryItem.Color = sourceItem.Color;
            newInventoryItem.Count = 1;
            BlackthornPatternItemCopyHelper.CopyProgressionData(sourceItem, newInventoryItem);
            ItemAppearanceService.RecordOriginalAppearance(sourceItem, newInventoryItem);
            return newInventoryItem;
        }

        private static DbInventoryItem CreateGlowingItem(DbInventoryItem sourceItem, int effectId)
        {
            DbItemUnique unique = new DbItemUnique(sourceItem.Template);
            BlackthornPatternItemCopyHelper.CopyItemProperties(sourceItem, unique);
            unique.Effect = effectId;

            DbInventoryItem newInventoryItem = GameInventoryItem.Create(unique);
            newInventoryItem.IsCrafted = sourceItem.IsCrafted;
            newInventoryItem.Creator = sourceItem.Creator;
            newInventoryItem.Color = sourceItem.Color;
            newInventoryItem.Count = 1;
            BlackthornPatternItemCopyHelper.CopyProgressionData(sourceItem, newInventoryItem);
            ItemAppearanceService.RecordOriginalAppearance(sourceItem, newInventoryItem);
            return newInventoryItem;
        }

        private static bool ApplySkinPattern(GamePlayer player, BlackthornPattern_Skin pattern, DbInventoryItem targetItem, int modelId, out string failureReason)
        {
            failureReason = string.Empty;

            if (modelId <= 0)
            {
                failureReason = "Select a skin option first.";
                return false;
            }

            if (!pattern.CanApplyToItem(targetItem, out failureReason))
                return false;

            DbSkinVendorItem selectedOption = PatternPreviewRoute.GetSkinOptions(player, pattern, targetItem)
                .FirstOrDefault(option => option.ModelID == modelId);

            if (selectedOption == null)
            {
                failureReason = "That skin option is not available for this pattern and item.";
                return false;
            }

            eInventorySlot replacementSlot = PatternInventoryHelper.GetReplacementSlot(targetItem);
            eInventorySlot availableSlot = PatternInventoryHelper.IsEquippedItem(targetItem)
                ? replacementSlot
                : player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (availableSlot == eInventorySlot.Invalid)
            {
                failureReason = "You need an empty backpack slot to apply this skin.";
                return false;
            }

            BlackthornPattern_ExtractedSkin extractedSkin = pattern as BlackthornPattern_ExtractedSkin;
            DbInventoryItem newInventoryItem = CreateSkinnedItem(
                targetItem,
                selectedOption.ModelID,
                extractedSkin?.CapturedExtension,
                extractedSkin?.GetResultingAllowedClasses(targetItem));
            player.Inventory.RemoveItem(targetItem);
            player.Inventory.RemoveItem(pattern);
            player.Inventory.AddItem(replacementSlot, newInventoryItem);
            player.Out.SendInventoryItemsUpdate([newInventoryItem]);
            player.SaveIntoDatabase();
            return true;
        }

        private static bool ApplyGlowPattern(GamePlayer player, BlackthornPattern_Glow pattern, DbInventoryItem targetItem, int effectId, out string failureReason)
        {
            failureReason = string.Empty;

            if (effectId <= 0)
            {
                failureReason = "Select a glow option first.";
                return false;
            }

            if (!pattern.CanApplyToItem(targetItem, out failureReason))
                return false;

            bool validGlow = PatternPreviewRoute.GetGlowOptions(pattern, targetItem)
                .Any(option => option.effect == effectId && option.canApply);

            if (!validGlow)
            {
                failureReason = "That glow option is not available for this pattern and item.";
                return false;
            }

            eInventorySlot replacementSlot = PatternInventoryHelper.GetReplacementSlot(targetItem);
            eInventorySlot availableSlot = PatternInventoryHelper.IsEquippedItem(targetItem)
                ? replacementSlot
                : player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (availableSlot == eInventorySlot.Invalid)
            {
                failureReason = "You need an empty backpack slot to apply this glow.";
                return false;
            }

            DbInventoryItem newInventoryItem = CreateGlowingItem(targetItem, effectId);
            player.Inventory.RemoveItem(targetItem);
            player.Inventory.RemoveItem(pattern);
            player.Inventory.AddItem(replacementSlot, newInventoryItem);
            player.Out.SendInventoryItemsUpdate([newInventoryItem]);
            player.SaveIntoDatabase();
            return true;
        }

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null) return;

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();
            PatternRequestDto dto = JsonConvert.DeserializeObject<PatternRequestDto>(body);

            if (string.IsNullOrWhiteSpace(dto?.patternObjectId) || string.IsNullOrWhiteSpace(dto.targetObjectId))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "missing data" });
                return;
            }

            var responseCompletionSource = new TaskCompletionSource<object>();
            GameLoopService.Instance.Post(static state =>
            {
                var (player, responseCompletionSource, patternObjectId, targetObjectId, selectedModelId, selectedEffectId) = state;
                try
                {
                    List<DbInventoryItem> backpackItems = PatternInventoryHelper.GetPatternSourceItems(player);
                    List<DbInventoryItem> targetItems = PatternInventoryHelper.GetPatternTargetItems(player);

                    BlackthornPattern pattern = backpackItems
                        .FirstOrDefault(item => item.ObjectId == patternObjectId) as BlackthornPattern;
                    DbInventoryItem targetItem = targetItems.FirstOrDefault(item => item.ObjectId == targetObjectId);

                    if (pattern == null || targetItem == null)
                    {
                        responseCompletionSource.SetResult(new { success = false, error = "pattern or target item not found" });
                        return;
                    }

                    if (ItemLock.IsBlocked(player, pattern, "used by a pattern") ||
                        ItemLock.IsBlocked(player, targetItem, "modified by a pattern"))
                    {
                        responseCompletionSource.SetResult(new { success = false, error = "Quest items cannot be used by patterns" });
                        return;
                    }

                    if (!pattern.CanBeUsedBy(player, out string usageFailureReason))
                    {
                        responseCompletionSource.SetResult(new { success = false, error = usageFailureReason });
                        return;
                    }

                    if (!pattern.CanApplyToItem(targetItem, out string failureReason))
                    {
                        responseCompletionSource.SetResult(new { success = false, error = failureReason });
                        return;
                    }

                    object patternSnapshot = AuditLogService.SnapshotItem(pattern);
                    object targetItemSnapshot = AuditLogService.SnapshotItem(targetItem);
                    bool applied;
                    string error = null;
                    player.TempProperties.RemoveProperty(BlackthornPattern.LastApiApplySuccessProperty);
                    player.TempProperties.RemoveProperty(BlackthornPattern.LastApiApplyMessageProperty);
                    player.TempProperties.RemoveProperty(BlackthornPattern.LastApiApplyFailureCodeProperty);

                    if (!PatternApplicationPreflight.CanApply(player, pattern, targetItem, out string preflightFailureCode, out string preflightFailureReason))
                    {
                        AuditLogService.Record(player, AuditLogService.PatternUsedViaApi, new
                        {
                            player = AuditLogService.SnapshotPlayer(player),
                            pattern = patternSnapshot,
                            targetItem = targetItemSnapshot,
                            patternType = pattern.GetType().Name,
                            selectedModelId = selectedModelId > 0 ? (int?)selectedModelId : null,
                            selectedEffectId = selectedEffectId > 0 ? (int?)selectedEffectId : null,
                            apiSuccess = false,
                            patternConsumed = false,
                            failureCode = preflightFailureCode,
                            message = (string)null,
                            error = preflightFailureReason
                        });
                        responseCompletionSource.SetResult(new
                        {
                            success = false,
                            patternConsumed = false,
                            errorCode = preflightFailureCode,
                            error = preflightFailureReason
                        });
                        return;
                    }

                    if (pattern is BlackthornPattern_Skin skinPattern)
                    {
                        applied = ApplySkinPattern(player, skinPattern, targetItem, selectedModelId, out error);
                    }
                    else if (pattern is BlackthornPattern_Glow glowPattern)
                    {
                        applied = ApplyGlowPattern(player, glowPattern, targetItem, selectedEffectId, out error);
                    }
                    else if (pattern.Id_nb?.Contains("ethereal", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        applied = pattern.Combine(player, targetItem);
                    }
                    else
                    {
                        applied = pattern.ApplyPattern(player, targetItem);
                    }

                    bool apiSuccess = player.TempProperties.GetProperty<bool>(BlackthornPattern.LastApiApplySuccessProperty, applied);
                    string apiMessage = player.TempProperties.GetProperty<string>(BlackthornPattern.LastApiApplyMessageProperty, null);
                    string failureCode = player.TempProperties.GetProperty<string>(BlackthornPattern.LastApiApplyFailureCodeProperty, null);
                    player.TempProperties.RemoveProperty(BlackthornPattern.LastApiApplySuccessProperty);
                    player.TempProperties.RemoveProperty(BlackthornPattern.LastApiApplyMessageProperty);
                    player.TempProperties.RemoveProperty(BlackthornPattern.LastApiApplyFailureCodeProperty);

                    string message = apiMessage ?? (apiSuccess ? $"Applied {pattern.Name} to {targetItem.Name}." : null);
                    string responseError = apiSuccess ? null : error ?? apiMessage ?? "Pattern could not be applied.";
                    failureCode ??= apiSuccess ? null : error != null ? "application_rejected" : "application_failed";

                    AuditLogService.Record(player, AuditLogService.PatternUsedViaApi, new
                    {
                        player = AuditLogService.SnapshotPlayer(player),
                        pattern = patternSnapshot,
                        targetItem = targetItemSnapshot,
                        patternType = pattern.GetType().Name,
                        selectedModelId = selectedModelId > 0 ? (int?)selectedModelId : null,
                        selectedEffectId = selectedEffectId > 0 ? (int?)selectedEffectId : null,
                        apiSuccess,
                        patternConsumed = applied,
                        failureCode,
                        message,
                        error = responseError
                    });

                    responseCompletionSource.SetResult(new
                    {
                        success = apiSuccess,
                        patternConsumed = applied,
                        errorCode = failureCode,
                        message,
                        error = responseError
                    });
                }
                catch (Exception exception)
                {
                    // Propagate gameplay failures to the HTTP handler so it can finish the request.
                    responseCompletionSource.TrySetException(exception);
                }
            }, (Player, responseCompletionSource, dto.patternObjectId, dto.targetObjectId, dto.selectedModelId, dto.selectedEffectId));

            await c.Response.WriteAsJsonAsync(await responseCompletionSource.Task);
            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/patterns/preview-visual", "Preview a pattern skin on the equipped character")]
    public class PatternPreviewVisualRoute : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null) return;

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();
            PatternPreviewVisualRequestDto dto = JsonConvert.DeserializeObject<PatternPreviewVisualRequestDto>(body);

            if (string.IsNullOrWhiteSpace(dto?.targetObjectId) || dto.modelId <= 0 && dto.effectId <= 0)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "missing preview data" });
                return;
            }

            var responseCompletionSource = new TaskCompletionSource<object>();
            GameLoopService.Instance.Post(static state =>
            {
                var (player, responseCompletionSource, targetObjectId, modelId, effectId, extension) = state;
                DbInventoryItem targetItem = PatternInventoryHelper.GetPatternTargetItems(player)
                    .FirstOrDefault(item => item.ObjectId == targetObjectId);

                if (targetItem == null)
                {
                    responseCompletionSource.SetResult(new { success = false, error = "target item not found" });
                    return;
                }

                eInventorySlot visualSlot = PatternInventoryHelper.GetVisualPreviewSlot(targetItem);

                // The override is drawn over whatever is worn in that slot, so with the slot empty
                // there is nothing for it to show and the player would be left wondering.
                if (player.Inventory.GetItem(visualSlot) == null)
                {
                    responseCompletionSource.SetResult(new
                    {
                        success = false,
                        error = $"Equip something in the {GlobalConstants.SlotToName((int) visualSlot)} slot to see this preview on your character.",
                    });
                    return;
                }

                player.TempProperties.SetProperty($"visual_item_{(int)visualSlot}", new PatternVisualOverride
                {
                    ModelId = modelId,
                    EffectId = effectId,
                    Extension = extension,
                });
                player.Out.SendInventorySlotsUpdate([visualSlot]);
                player.Out.SendUpdateWeaponAndArmorStats();
                player.BroadcastLivingEquipmentUpdate();

                responseCompletionSource.SetResult(new { success = true });
            }, (Player, responseCompletionSource, dto.targetObjectId, dto.modelId, dto.effectId, dto.extension));

            await c.Response.WriteAsJsonAsync(await responseCompletionSource.Task);
            taskCompletionSource.SetResult();
        }
    }

    [APIRoute(APIMethod.POST, "/patterns/clear-visual-preview", "Clear pattern visual previews")]
    public class PatternClearVisualPreviewRoute : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null) return;

            var responseCompletionSource = new TaskCompletionSource<object>();
            GameLoopService.Instance.Post(static state =>
            {
                var (player, responseCompletionSource) = state;
                List<eInventorySlot> slots = new List<eInventorySlot>();

                for (int slot = (int)eInventorySlot.MinEquipable; slot <= (int)eInventorySlot.MaxEquipable; slot++)
                {
                    string key = $"visual_item_{slot}";
                    if (player.TempProperties.GetProperty<PatternVisualOverride>(key) == null)
                        continue;

                    player.TempProperties.RemoveProperty(key);
                    slots.Add((eInventorySlot)slot);
                }

                if (slots.Count > 0)
                {
                    player.Out.SendInventorySlotsUpdate(slots);
                    player.Out.SendUpdateWeaponAndArmorStats();
                    player.BroadcastLivingEquipmentUpdate();
                }

                responseCompletionSource.SetResult(new { success = true });
            }, (Player, responseCompletionSource));

            await c.Response.WriteAsJsonAsync(await responseCompletionSource.Task);
            taskCompletionSource.SetResult();
        }
    }
}
