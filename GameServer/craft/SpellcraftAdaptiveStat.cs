using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.PropertyCalc;

namespace DOL.GS
{
    /// <summary>
    /// The stat half of a Spellcraft enhancement. Instead of writing a fixed stat into the item, each awakened
    /// Spellcraft item adds to whichever of its wearer's main stats (or Constitution) is furthest below the item
    /// bonus cap, and is worked out again whenever the wearer's equipment changes. It never pushes a stat past
    /// the cap, so it only ever fills a real gap.
    /// </summary>
    public static class SpellcraftAdaptiveStat
    {
        private const string AppliedProperty = "SPELLCRAFT_ADAPTIVE_STAT_APPLIED";

        /// <summary>
        /// The most a Spellcraft enhancement can add once fully awakened, from the item's level before enhancing.
        /// </summary>
        public static int GetFullValue(int itemLevel)
        {
            return Math.Max(1, (int)Math.Round(itemLevel * 0.75, MidpointRounding.AwayFromZero));
        }

        /// <summary>
        /// Adds the stat again after every item bonus was cleared and rebuilt (login, region change), when
        /// nothing it added last time is left to take off.
        /// </summary>
        public static void Reapply(GamePlayer player)
        {
            player?.TempProperties.RemoveProperty(AppliedProperty);
            Refresh(player);
        }

        /// <summary>
        /// Removes what was added last time and adds it again for the equipment the player wears now.
        /// </summary>
        public static void Refresh(GamePlayer player)
        {
            if (player?.Inventory == null)
                return;

            List<(eProperty property, int value)> previous = player.TempProperties.GetProperty<List<(eProperty property, int value)>>(AppliedProperty);
            if (previous != null)
            {
                foreach ((eProperty property, int value) in previous)
                    player.ItemBonus[property] -= value;
            }

            List<(eProperty property, int value)> applied = new();
            if (!SpellCrafting.IsPlayerInRvR(player))
            {
                List<eProperty> candidates = GetCandidateStats(player);
                foreach (DbInventoryItem item in player.Inventory.EquippedItems)
                {
                    int value = GetCurrentValue(item);
                    if (value <= 0 || !SpellCrafting.IsSpellcraftEnhancementItemInUse(player, item))
                        continue;

                    // Each item fills the stat that is furthest below its cap at that moment.
                    eProperty best = eProperty.Undefined;
                    int bestGap = 0;
                    foreach (eProperty property in candidates)
                    {
                        int gap = GetCap(player, property) - player.ItemBonus[property];
                        if (gap > bestGap)
                        {
                            best = property;
                            bestGap = gap;
                        }
                    }

                    if (best == eProperty.Undefined)
                        continue;

                    int add = Math.Min(value, bestGap);
                    player.ItemBonus[best] += add;
                    applied.Add((best, add));
                }
            }

            player.TempProperties.SetProperty(AppliedProperty, applied);
        }

        /// <summary>
        /// What the item's Spellcraft enhancement adds at its current awakening step. Zero for items without one,
        /// and for items infused before the adaptive stat existed (those keep the stat written into the item).
        /// </summary>
        public static int GetCurrentValue(DbInventoryItem item)
        {
            if (item?.ItemData?.HasSpellcraftEnhancement != true)
                return 0;

            int? step = item.ItemData.GetMetadata()?.AdditionalData?.SpellcraftStepsApplied;
            if (step == null)
                return 0;

            int itemLevel = item.ItemData.ItemLevelPreEnhancement > 0 ? item.ItemData.ItemLevelPreEnhancement : item.Level;
            return QualityAssessmentService.GetAwakenedValue(GetFullValue(itemLevel), step.Value);
        }

        /// <summary>
        /// The stats an adaptive bonus may go to: the class's main stats and Constitution.
        /// </summary>
        public static List<eProperty> GetCandidateStats(GamePlayer player)
        {
            ICharacterClass characterClass = player.CharacterClass;
            return new[]
                {
                    characterClass?.PrimaryStat.StatToProperty() ?? eProperty.Undefined,
                    characterClass?.SecondaryStat.StatToProperty() ?? eProperty.Undefined,
                    characterClass?.TertiaryStat.StatToProperty() ?? eProperty.Undefined,
                    characterClass?.ManaStat.StatToProperty() ?? eProperty.Undefined,
                    eProperty.Constitution,
                }
                .Where(property => property >= eProperty.Stat_First && property <= eProperty.Stat_Last)
                .Distinct()
                .ToList();
        }

        private static int GetCap(GamePlayer player, eProperty property)
        {
            return StatCalculator.GetItemBonusCap(player) + StatCalculator.GetItemBonusCapIncrease(player, property);
        }
    }
}
