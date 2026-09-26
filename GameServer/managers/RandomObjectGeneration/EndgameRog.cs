using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Events;

namespace DOL.GS
{
    public enum EndgameRogSource
    {
        Fz50Unnamed,
        Fz50Named,
        EpicBossLoop,
        FzBoss,
        DfPrinces,
        LegionDragon,
        KingsOrder
    }

    public sealed record EndgameRogResult(GeneratedUniqueItem Item, string UnassignedProc);

    public static partial class EndgameRog
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        private const int ChestItemType = 25;
        private const int HelmItemType = 21;

        static EndgameRog()
        {
            BuildSpeedTable();
            BuildSkinTable();
            BuildProcIndex();
        }

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            int unassigned = 0;

            foreach (ProcEntry entry in ProcValues)
            {
                if (entry.SpellId != 0)
                    continue;

                unassigned++;
                log.Warn($"ENDGAME ROG: proc spell unassigned for {entry.Describe()}");
            }

            if (unassigned > 0)
                log.Warn($"ENDGAME ROG: {unassigned} of {ProcValues.Length} proc spells are unassigned and will generate items without a proc.");
        }

        public static EndgameRogResult Generate(EndgameRogSource source, eRealm realm, eCharacterClass cls, GamePlayer player)
        {
            if (!Sources.TryGetValue(source, out SourceRow row))
            {
                log.Error($"ENDGAME ROG: no source row for {source}");
                return null;
            }

            byte level = (byte)Util.Random(row.LevelMin, row.LevelMax);
            eObjectType objectType = AtlasROGManager.GetEndgameObjectType(realm, cls, level, player);

            GeneratedUniqueItem item = new GeneratedUniqueItem(false, realm, cls, level, objectType, row.UtilMin, row.UtilMax, SpeedFor(source));

            // Safe to write SPD_ABS here: model, name and hand were all chosen during construction from the mainhand speed.
            if (item.Item_Type == (int)eInventorySlot.LeftHandWeapon)
            {
                eShape offhandShape = Classify(item.Object_Type, item.Item_Type, item.Type_Damage);

                if (IsOffhandShape(offhandShape))
                {
                    SpeedRow offhandRow = FindSpeedRow((eRealm)item.Realm, offhandShape, item.Type_Damage);

                    if (offhandRow != null)
                        item.SPD_ABS = PickSpeed(offhandRow, row.Speed == eSpeedColumn.Si);
                }
            }

            item.GenerateItemQuality(row.QualityMin, row.QualityMax);

            string unassignedProc = ApplyProc(item, row);
            ApplySkin(item, row);

            item.PackageID = "ENDGAME_ROG";
            item.Description = "Blackthorn Endgame ROG | " + cls;
            item.IsTradable = true;
            item.AllowAdd = true;

            return new EndgameRogResult(item, unassignedProc);
        }

        public static Func<GeneratedUniqueItem, int> SpeedFor(EndgameRogSource source)
        {
            bool si = Sources[source].Speed == eSpeedColumn.Si;

            return item =>
            {
                eShape shape = Classify(item.Object_Type, item.Item_Type, item.Type_Damage);

                if (shape == eShape.Unknown)
                    return item.SPD_ABS;

                SpeedRow speedRow = FindSpeedRow((eRealm)item.Realm, shape, item.Type_Damage);

                if (speedRow == null)
                    return item.SPD_ABS;

                return PickSpeed(speedRow, si);
            };
        }

        private static SpeedRow FindSpeedRow(eRealm realm, eShape shape, int damageType)
        {
            if (!Speeds.TryGetValue((realm, shape), out List<SpeedRow> rows))
                return null;

            return rows.FirstOrDefault(r => r.DamageType == damageType)
                   ?? rows.FirstOrDefault(r => r.DamageType == 0);
        }

        private static int PickSpeed(SpeedRow row, bool si)
        {
            int min = si ? row.SiMin : row.CraftedMin;
            int max = si ? row.SiMax : row.CraftedMax;
            return Util.Chance(50) ? min : max;
        }

        private static string ApplyProc(GeneratedUniqueItem item, SourceRow row)
        {
            eObjectType type = (eObjectType)item.Object_Type;

            if (type == eObjectType.Instrument || type == eObjectType.Magical)
                return null;

            (eProcType Type, int Weight)[] distribution = IsArmor(item.Object_Type) ? ArmorProcDistribution : WeaponProcDistribution;

            eProcType procType = PickWeighted(distribution);
            eProcTier tier = (eProcTier)Util.Random((int)row.TierMin, (int)row.TierMax);
            bool chest = item.Item_Type == ChestItemType;

            eDamageType variant = eDamageType.Natural;
            if (ProcVariants.TryGetValue(procType, out eDamageType[] variants))
                variant = variants[Util.Random(0, variants.Length - 1)];

            if (!ProcIndex.TryGetValue((procType, variant, tier, chest), out ProcEntry entry) && chest)
                ProcIndex.TryGetValue((procType, variant, tier, false), out entry);

            if (entry == null)
            {
                log.Warn($"ENDGAME ROG: no proc table entry for {procType} {variant} tier {tier} chest {chest}");
                return $"{procType} {tier}";
            }

            if (entry.SpellId == 0 || SkillBase.GetSpellByID(entry.SpellId) == null)
            {
                log.Warn($"ENDGAME ROG: proc spell unassigned for {entry.Describe()}, item generated without a proc");
                return entry.Describe();
            }

            item.ProcSpellID = entry.SpellId;
            item.ProcChance = 10;
            item.LevelRequirement = 47;
            return null;
        }

        private static void ApplySkin(GeneratedUniqueItem item, SourceRow row)
        {
            eSkinPool pool = PickSkinPool(row);

            if (pool == eSkinPool.Regular)
                return;

            eShape shape;

            if (IsArmor(item.Object_Type))
            {
                if (item.Item_Type != HelmItemType)
                    return;

                shape = eShape.Helm;
            }
            else
            {
                shape = Classify(item.Object_Type, item.Item_Type, item.Type_Damage);
            }

            if (shape == eShape.Unknown)
                return;

            if (!SkinsByShape.TryGetValue(shape, out List<SkinEntry> entries))
                return;

            List<SkinEntry> candidates = entries
                .Where(s => (s.Realm == eRealm.None || s.Realm == (eRealm)item.Realm)
                            && (s.DamageType == 0 || s.DamageType == item.Type_Damage)
                            && (shape == eShape.Helm || s.Pool == pool))
                .ToList();

            if (candidates.Count == 0)
                return;

            item.Model = candidates[Util.Random(0, candidates.Count - 1)].Model;

            if (!IsModelNamedShape(shape))
                return;

            if (!item.TryRenameFromModel())
                log.Warn($"ENDGAME ROG: no item name for skin model {item.Model} ({shape}), item keeps the name '{item.Name}'");
        }

        /// <summary>
        /// Shapes whose item name comes from the model rather than a generic word like "Longbow" or "Scythe".
        /// </summary>
        private static bool IsModelNamedShape(eShape shape)
        {
            return shape is eShape.SlashMainhand
                or eShape.SlashOffhand
                or eShape.CrushMainhand
                or eShape.CrushOffhand
                or eShape.ThrustMainhand
                or eShape.ThrustOffhand
                or eShape.Twohand
                or eShape.Polearm
                or eShape.Flexible
                or eShape.SwordMainhand
                or eShape.SwordTwohand
                or eShape.HammerMainhand
                or eShape.HammerTwohand
                or eShape.AxeMainhand
                or eShape.AxeLefthand
                or eShape.AxeTwohand
                or eShape.PiercingMainhand
                or eShape.PiercingOffhand
                or eShape.BladesMainhand
                or eShape.BladesOffhand
                or eShape.BluntMainhand
                or eShape.BluntOffhand
                or eShape.LargeWeapons
                or eShape.Claws
                or eShape.Spear
                or eShape.CelticSpear;
        }

        private static eSkinPool PickSkinPool(SourceRow row)
        {
            int total = row.RegularWeight + row.SiWeight + row.ToaWeight;

            if (total <= 0)
                return eSkinPool.Regular;

            int roll = Util.Random(1, total);

            if (roll <= row.RegularWeight)
                return eSkinPool.Regular;

            return roll <= row.RegularWeight + row.SiWeight ? eSkinPool.Si : eSkinPool.Toa;
        }

        private static bool IsArmor(int objectType)
        {
            return objectType >= (int)eObjectType._FirstArmor && objectType <= (int)eObjectType._LastArmor;
        }

        private static eProcType PickWeighted((eProcType Type, int Weight)[] distribution)
        {
            int total = distribution.Sum(d => d.Weight);
            int roll = Util.Random(1, total);

            foreach ((eProcType type, int weight) in distribution)
            {
                roll -= weight;

                if (roll <= 0)
                    return type;
            }

            return distribution[0].Type;
        }
    }
}
