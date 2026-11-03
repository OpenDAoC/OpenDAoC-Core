using System.Collections.Generic;

namespace DOL.GS
{
    public static partial class EndgameRog
    {
        private enum eShape
        {
            Unknown,
            SlashMainhand,
            SlashOffhand,
            CrushMainhand,
            CrushOffhand,
            ThrustMainhand,
            ThrustOffhand,
            Twohand,
            Polearm,
            Flexible,
            Staff,
            Longbow,
            Crossbow,
            ShortBow,
            ShieldSmall,
            ShieldMedium,
            ShieldLarge,
            SwordMainhand,
            SwordTwohand,
            HammerMainhand,
            HammerTwohand,
            AxeMainhand,
            AxeLefthand,
            AxeTwohand,
            Spear,
            Claws,
            CompositeBow,
            PiercingMainhand,
            PiercingOffhand,
            BladesMainhand,
            BladesOffhand,
            BluntMainhand,
            BluntOffhand,
            Scythe,
            CelticSpear,
            LargeWeapons,
            RecurveBow,
            Instrument,
            Helm
        }

        private static eShape Classify(int objectType, int itemType, int damageType)
        {
            bool offhand = itemType == (int)eInventorySlot.LeftHandWeapon;
            bool twohand = itemType == (int)eInventorySlot.TwoHandWeapon;

            switch ((eObjectType)objectType)
            {
                case eObjectType.SlashingWeapon: return offhand ? eShape.SlashOffhand : eShape.SlashMainhand;
                case eObjectType.CrushingWeapon: return offhand ? eShape.CrushOffhand : eShape.CrushMainhand;
                case eObjectType.ThrustWeapon: return offhand ? eShape.ThrustOffhand : eShape.ThrustMainhand;
                case eObjectType.TwoHandedWeapon: return eShape.Twohand;
                case eObjectType.PolearmWeapon: return eShape.Polearm;
                case eObjectType.Flexible: return eShape.Flexible;
                case eObjectType.Longbow: return eShape.Longbow;
                case eObjectType.Crossbow: return eShape.Crossbow;
                case eObjectType.Fired: return eShape.ShortBow;

                case eObjectType.Sword: return twohand ? eShape.SwordTwohand : eShape.SwordMainhand;
                case eObjectType.Hammer: return twohand ? eShape.HammerTwohand : eShape.HammerMainhand;
                case eObjectType.Axe: return twohand ? eShape.AxeTwohand : eShape.AxeMainhand;
                case eObjectType.LeftAxe: return eShape.AxeLefthand;
                case eObjectType.Spear: return eShape.Spear;
                case eObjectType.HandToHand: return eShape.Claws;
                case eObjectType.CompositeBow: return eShape.CompositeBow;

                case eObjectType.Blades: return offhand ? eShape.BladesOffhand : eShape.BladesMainhand;
                case eObjectType.Blunt: return offhand ? eShape.BluntOffhand : eShape.BluntMainhand;
                case eObjectType.Piercing: return offhand ? eShape.PiercingOffhand : eShape.PiercingMainhand;
                case eObjectType.LargeWeapons: return eShape.LargeWeapons;
                case eObjectType.CelticSpear: return eShape.CelticSpear;
                case eObjectType.Scythe: return eShape.Scythe;
                case eObjectType.RecurveBow: return eShape.RecurveBow;

                case eObjectType.Staff: return eShape.Staff;
                case eObjectType.Instrument: return eShape.Instrument;
                case eObjectType.Shield:
                    return damageType switch
                    {
                        3 => eShape.ShieldLarge,
                        2 => eShape.ShieldMedium,
                        _ => eShape.ShieldSmall
                    };
            }

            return eShape.Unknown;
        }

        private static bool IsOffhandShape(eShape shape)
        {
            return shape is eShape.SlashOffhand
                or eShape.CrushOffhand
                or eShape.ThrustOffhand
                or eShape.BladesOffhand
                or eShape.BluntOffhand
                or eShape.PiercingOffhand;
        }

        private enum eSpeedColumn { Crafted, Si }

        private enum eSkinPool { Regular, Si, Toa }

        private enum eProcTier { D, C, B, A }

        private sealed record SourceRow(
            int RegularWeight,
            int SiWeight,
            int ToaWeight,
            int GlowWeight,
            double UtilMin,
            double UtilMax,
            eProcTier TierMin,
            eProcTier TierMax,
            eSpeedColumn Speed,
            int QualityMin,
            int QualityMax,
            int LevelMin,
            int LevelMax);

        private static readonly Dictionary<EndgameRogSource, SourceRow> Sources = new()
        {
            [EndgameRogSource.Fz50Unnamed] = new(75, 25, 0, 0, 49, 57, eProcTier.D, eProcTier.C, eSpeedColumn.Crafted, 97, 100, 49, 51),
            [EndgameRogSource.Fz50Named] = new(50, 50, 0, 0, 52, 60, eProcTier.D, eProcTier.C, eSpeedColumn.Crafted, 98, 100, 50, 51),
            [EndgameRogSource.EpicBossLoop] = new(0, 80, 20, 0, 55, 64, eProcTier.C, eProcTier.B, eSpeedColumn.Crafted, 99, 100, 50, 51),
            [EndgameRogSource.FzBoss] = new(0, 70, 30, 0, 59, 68, eProcTier.C, eProcTier.B, eSpeedColumn.Si, 99, 100, 51, 51),
            [EndgameRogSource.DfPrinces] = new(0, 60, 40, 0, 61, 70, eProcTier.B, eProcTier.A, eSpeedColumn.Si, 100, 100, 51, 51),
            [EndgameRogSource.LegionDragon] = new(0, 50, 50, 0, 63, 73, eProcTier.A, eProcTier.A, eSpeedColumn.Si, 100, 100, 51, 51),
            [EndgameRogSource.KingsOrder] = new(0, 0, 100, 0, 63, 75, eProcTier.A, eProcTier.A, eSpeedColumn.Si, 100, 100, 51, 51)
        };

        private enum eProcType
        {
            DirectDamage,
            Lifedrain,
            DamageOverTime,
            DamageAdd,
            AoeDirectDamage,
            DamageShield,
            MeleeHealthBuffer,
            Heal,
            Endurance,
            Power,
            Haste,
            HealthRegen,
            DexQuiDebuff,
            StrConDebuff,
            PercentPower
        }

        private sealed record ProcEntry(eProcType Type, eDamageType Variant, eProcTier Tier, bool Chest, int Value, int SpellId)
        {
            public string Describe()
            {
                string variant = Variant == eDamageType.Natural ? string.Empty : " " + Variant;
                string chest = Chest ? " chest" : string.Empty;
                return $"{Type}{variant} tier {Tier}{chest} value {Value}";
            }
        }

        // Tier endpoints use existing world spells. SpellId 0 is reserved for currently unused proc families.
        private static readonly ProcEntry[] ProcValues =
        {
            new(eProcType.DirectDamage, eDamageType.Cold, eProcTier.D, false, 97, 311361),
            new(eProcType.DirectDamage, eDamageType.Cold, eProcTier.C, false, 99, 311363),
            new(eProcType.DirectDamage, eDamageType.Cold, eProcTier.B, false, 101, 311365),
            new(eProcType.DirectDamage, eDamageType.Cold, eProcTier.A, false, 103, 311367),
            new(eProcType.DirectDamage, eDamageType.Heat, eProcTier.D, false, 97, 311381),
            new(eProcType.DirectDamage, eDamageType.Heat, eProcTier.C, false, 99, 311383),
            new(eProcType.DirectDamage, eDamageType.Heat, eProcTier.B, false, 101, 311385),
            new(eProcType.DirectDamage, eDamageType.Heat, eProcTier.A, false, 103, 311387),
            new(eProcType.DirectDamage, eDamageType.Spirit, eProcTier.D, false, 97, 311391),
            new(eProcType.DirectDamage, eDamageType.Spirit, eProcTier.C, false, 99, 311393),
            new(eProcType.DirectDamage, eDamageType.Spirit, eProcTier.B, false, 101, 311395),
            new(eProcType.DirectDamage, eDamageType.Spirit, eProcTier.A, false, 103, 321396),
            new(eProcType.DirectDamage, eDamageType.Energy, eProcTier.D, false, 97, 311371),
            new(eProcType.DirectDamage, eDamageType.Energy, eProcTier.C, false, 99, 311373),
            new(eProcType.DirectDamage, eDamageType.Energy, eProcTier.B, false, 101, 311375),
            new(eProcType.DirectDamage, eDamageType.Energy, eProcTier.A, false, 103, 321377),

            new(eProcType.Lifedrain, eDamageType.Body, eProcTier.D, false, 67, 311251),
            new(eProcType.Lifedrain, eDamageType.Body, eProcTier.C, false, 69, 311253),
            new(eProcType.Lifedrain, eDamageType.Body, eProcTier.B, false, 71, 311255),
            new(eProcType.Lifedrain, eDamageType.Body, eProcTier.A, false, 73, 311257),
            new(eProcType.Lifedrain, eDamageType.Cold, eProcTier.D, false, 67, 311261),
            new(eProcType.Lifedrain, eDamageType.Cold, eProcTier.C, false, 69, 311263),
            new(eProcType.Lifedrain, eDamageType.Cold, eProcTier.B, false, 71, 311265),
            new(eProcType.Lifedrain, eDamageType.Cold, eProcTier.A, false, 73, 311267),

            new(eProcType.DamageOverTime, eDamageType.Body, eProcTier.D, false, 65, 311240),
            new(eProcType.DamageOverTime, eDamageType.Body, eProcTier.C, false, 66, 311241),
            new(eProcType.DamageOverTime, eDamageType.Body, eProcTier.B, false, 67, 311242),
            new(eProcType.DamageOverTime, eDamageType.Body, eProcTier.A, false, 68, 311243),
            new(eProcType.DamageOverTime, eDamageType.Energy, eProcTier.D, false, 65, 311530),
            new(eProcType.DamageOverTime, eDamageType.Energy, eProcTier.C, false, 66, 311531),
            new(eProcType.DamageOverTime, eDamageType.Energy, eProcTier.B, false, 67, 311532),
            new(eProcType.DamageOverTime, eDamageType.Energy, eProcTier.A, false, 68, 311533),
            new(eProcType.DamageOverTime, eDamageType.Heat, eProcTier.D, false, 65, 311540),
            new(eProcType.DamageOverTime, eDamageType.Heat, eProcTier.C, false, 66, 311541),
            new(eProcType.DamageOverTime, eDamageType.Heat, eProcTier.B, false, 67, 311542),
            new(eProcType.DamageOverTime, eDamageType.Heat, eProcTier.A, false, 68, 311543),
            new(eProcType.DamageOverTime, eDamageType.Matter, eProcTier.D, false, 65, 311550),
            new(eProcType.DamageOverTime, eDamageType.Matter, eProcTier.C, false, 66, 311551),
            new(eProcType.DamageOverTime, eDamageType.Matter, eProcTier.B, false, 67, 311552),
            new(eProcType.DamageOverTime, eDamageType.Matter, eProcTier.A, false, 68, 311553),

            new(eProcType.DamageAdd, eDamageType.Natural, eProcTier.D, false, 114, 311010),
            new(eProcType.DamageAdd, eDamageType.Natural, eProcTier.C, false, 115, 311011),
            new(eProcType.DamageAdd, eDamageType.Natural, eProcTier.B, false, 116, 311012),
            new(eProcType.DamageAdd, eDamageType.Natural, eProcTier.A, false, 117, 311013),

            new(eProcType.AoeDirectDamage, eDamageType.Natural, eProcTier.D, false, 87, 0),
            new(eProcType.AoeDirectDamage, eDamageType.Natural, eProcTier.C, false, 89, 0),
            new(eProcType.AoeDirectDamage, eDamageType.Natural, eProcTier.B, false, 89, 0),
            new(eProcType.AoeDirectDamage, eDamageType.Natural, eProcTier.A, false, 93, 0),

            new(eProcType.DamageShield, eDamageType.Natural, eProcTier.D, false, 83, 0),
            new(eProcType.DamageShield, eDamageType.Natural, eProcTier.C, false, 85, 0),
            new(eProcType.DamageShield, eDamageType.Natural, eProcTier.B, false, 85, 0),
            new(eProcType.DamageShield, eDamageType.Natural, eProcTier.A, false, 89, 0),

            new(eProcType.MeleeHealthBuffer, eDamageType.Natural, eProcTier.D, false, 103, 311002),
            new(eProcType.MeleeHealthBuffer, eDamageType.Natural, eProcTier.C, false, 106, 311005),
            new(eProcType.MeleeHealthBuffer, eDamageType.Natural, eProcTier.B, false, 109, 311008),
            new(eProcType.MeleeHealthBuffer, eDamageType.Natural, eProcTier.A, false, 112, 311017),
            new(eProcType.MeleeHealthBuffer, eDamageType.Natural, eProcTier.D, true, 122, 311024),
            new(eProcType.MeleeHealthBuffer, eDamageType.Natural, eProcTier.C, true, 129, 311034),
            new(eProcType.MeleeHealthBuffer, eDamageType.Natural, eProcTier.B, true, 136, 311041),
            new(eProcType.MeleeHealthBuffer, eDamageType.Natural, eProcTier.A, true, 143, 311048),

            new(eProcType.Heal, eDamageType.Natural, eProcTier.D, false, 87, 390866),
            new(eProcType.Heal, eDamageType.Natural, eProcTier.C, false, 89, 390868),
            new(eProcType.Heal, eDamageType.Natural, eProcTier.B, false, 91, 390870),
            new(eProcType.Heal, eDamageType.Natural, eProcTier.A, false, 93, 390872),
            new(eProcType.Heal, eDamageType.Natural, eProcTier.D, true, 105, 311420),
            new(eProcType.Heal, eDamageType.Natural, eProcTier.C, true, 110, 311421),
            new(eProcType.Heal, eDamageType.Natural, eProcTier.B, true, 115, 311422),
            new(eProcType.Heal, eDamageType.Natural, eProcTier.A, true, 120, 311423),

            new(eProcType.Endurance, eDamageType.Natural, eProcTier.D, false, 73, 0),
            new(eProcType.Endurance, eDamageType.Natural, eProcTier.C, false, 76, 0),
            new(eProcType.Endurance, eDamageType.Natural, eProcTier.B, false, 76, 0),
            new(eProcType.Endurance, eDamageType.Natural, eProcTier.A, false, 82, 0),

            new(eProcType.Power, eDamageType.Natural, eProcTier.D, false, 93, 0),
            new(eProcType.Power, eDamageType.Natural, eProcTier.C, false, 96, 0),
            new(eProcType.Power, eDamageType.Natural, eProcTier.B, false, 96, 0),
            new(eProcType.Power, eDamageType.Natural, eProcTier.A, false, 102, 0),

            new(eProcType.Haste, eDamageType.Natural, eProcTier.D, false, 21, 24272),
            new(eProcType.Haste, eDamageType.Natural, eProcTier.C, false, 22, 24273),
            new(eProcType.Haste, eDamageType.Natural, eProcTier.B, false, 23, 24274),
            new(eProcType.Haste, eDamageType.Natural, eProcTier.A, false, 24, 24275),

            new(eProcType.HealthRegen, eDamageType.Natural, eProcTier.D, false, 53, 0),
            new(eProcType.HealthRegen, eDamageType.Natural, eProcTier.C, false, 55, 0),
            new(eProcType.HealthRegen, eDamageType.Natural, eProcTier.B, false, 55, 0),
            new(eProcType.HealthRegen, eDamageType.Natural, eProcTier.A, false, 59, 0),

            new(eProcType.DexQuiDebuff, eDamageType.Natural, eProcTier.D, false, 57, 312100),
            new(eProcType.DexQuiDebuff, eDamageType.Natural, eProcTier.C, false, 58, 312101),
            new(eProcType.DexQuiDebuff, eDamageType.Natural, eProcTier.B, false, 59, 312102),
            new(eProcType.DexQuiDebuff, eDamageType.Natural, eProcTier.A, false, 60, 312103),

            new(eProcType.StrConDebuff, eDamageType.Natural, eProcTier.D, false, 57, 0),
            new(eProcType.StrConDebuff, eDamageType.Natural, eProcTier.C, false, 58, 0),
            new(eProcType.StrConDebuff, eDamageType.Natural, eProcTier.B, false, 58, 0),
            new(eProcType.StrConDebuff, eDamageType.Natural, eProcTier.A, false, 60, 0),

            new(eProcType.PercentPower, eDamageType.Natural, eProcTier.D, false, 21, 0),
            new(eProcType.PercentPower, eDamageType.Natural, eProcTier.C, false, 22, 0),
            new(eProcType.PercentPower, eDamageType.Natural, eProcTier.B, false, 22, 0),
            new(eProcType.PercentPower, eDamageType.Natural, eProcTier.A, false, 24, 0)
        };

        private static readonly Dictionary<(eProcType Type, eDamageType Variant, eProcTier Tier, bool Chest), ProcEntry> ProcIndex = new();

        private static int GetProcSpellId(eProcType type, eDamageType variant, bool chest, int value)
        {
            // Spell IDs are consecutive except for the explicitly mapped world-spell gaps.
            return type switch
            {
                eProcType.DirectDamage => variant switch
                {
                    eDamageType.Cold => 311361 + value - 97,
                    eDamageType.Heat => 311381 + value - 97,
                    eDamageType.Spirit => value == 103 ? 321396 : 311391 + value - 97,
                    eDamageType.Energy => value >= 102 ? 321376 + value - 102 : 311371 + value - 97,
                    _ => 0
                },
                eProcType.Lifedrain => variant switch
                {
                    eDamageType.Body => 311251 + value - 67,
                    eDamageType.Cold => 311261 + value - 67,
                    _ => 0
                },
                eProcType.DamageOverTime => variant switch
                {
                    eDamageType.Body => 311240 + value - 65,
                    eDamageType.Matter => 311550 + value - 65,
                    eDamageType.Energy => 311530 + value - 65,
                    eDamageType.Heat => 311540 + value - 65,
                    _ => 0
                },
                eProcType.DamageAdd => 311010 + value - 114,
                eProcType.MeleeHealthBuffer when chest => value switch
                {
                    122 => 311024,
                    123 => 311025,
                    124 => 311029,
                    _ => 311030 + value - 125
                },
                eProcType.MeleeHealthBuffer => value >= 111 ? 311016 + value - 111 : 311002 + value - 103,
                eProcType.Heal when chest => value switch
                {
                    105 => 311420,
                    110 => 311421,
                    115 => 311422,
                    120 => 311423,
                    < 110 => 311429 + value - 106,
                    < 115 => 311433 + value - 111,
                    _ => 311437 + value - 116
                },
                eProcType.Heal => 390866 + value - 87,
                eProcType.DexQuiDebuff => 312100 + value - 57,
                eProcType.Haste => 24272 + value - 21,
                _ => 0
            };
        }

        private static void BuildProcIndex()
        {
            foreach (ProcEntry entry in ProcValues)
                ProcIndex.TryAdd((entry.Type, entry.Variant, entry.Tier, entry.Chest), entry);
        }

        private static readonly (eProcType Type, int Weight)[] ArmorProcDistribution =
        {
            (eProcType.MeleeHealthBuffer, 50),
            (eProcType.Heal, 30),
            (eProcType.DamageOverTime, 5),
            (eProcType.DirectDamage, 5),
            (eProcType.Lifedrain, 5),
            (eProcType.DexQuiDebuff, 5)
        };

        private static readonly (eProcType Type, int Weight)[] WeaponProcDistribution =
        {
            (eProcType.Lifedrain, 35),
            (eProcType.DirectDamage, 20),
            (eProcType.DamageOverTime, 20),
            (eProcType.MeleeHealthBuffer, 5),
            (eProcType.Heal, 5),
            (eProcType.DexQuiDebuff, 5),
            (eProcType.Haste, 5),
            (eProcType.DamageAdd, 5)
        };

        private static readonly Dictionary<eProcType, eDamageType[]> ProcVariants = new()
        {
            [eProcType.DirectDamage] = new[] { eDamageType.Cold, eDamageType.Heat, eDamageType.Spirit, eDamageType.Energy },
            [eProcType.DamageOverTime] = new[] { eDamageType.Body, eDamageType.Energy, eDamageType.Heat, eDamageType.Matter },
            [eProcType.Lifedrain] = new[] { eDamageType.Body, eDamageType.Cold }
        };

        private sealed record SpeedRow(int DamageType, int CraftedMin, int CraftedMax, int SiMin, int SiMax);

        private static readonly Dictionary<(eRealm, eShape), List<SpeedRow>> Speeds = new();

        private static void AddSpeed(eRealm realm, eShape shape, int damageType, int craftedMin, int craftedMax, int siMin, int siMax)
        {
            if (!Speeds.TryGetValue((realm, shape), out List<SpeedRow> rows))
            {
                rows = new List<SpeedRow>();
                Speeds[(realm, shape)] = rows;
            }

            rows.Add(new SpeedRow(damageType, craftedMin, craftedMax, siMin, siMax));
        }

        private static void BuildSpeedTable()
        {
            const int any = 0;
            int crush = (int)eDamageType.Crush;
            int slash = (int)eDamageType.Slash;
            int thrust = (int)eDamageType.Thrust;

            // Hibernia
            AddSpeed(eRealm.Hibernia, eShape.PiercingMainhand, any, 23, 39, 22, 43);
            AddSpeed(eRealm.Hibernia, eShape.PiercingOffhand, any, 23, 33, 22, 35);
            AddSpeed(eRealm.Hibernia, eShape.BladesMainhand, any, 24, 42, 24, 44);
            AddSpeed(eRealm.Hibernia, eShape.BladesOffhand, any, 24, 31, 24, 38);
            AddSpeed(eRealm.Hibernia, eShape.BluntMainhand, any, 26, 42, 26, 45);
            AddSpeed(eRealm.Hibernia, eShape.BluntOffhand, any, 26, 34, 26, 42);
            AddSpeed(eRealm.Hibernia, eShape.Scythe, any, 35, 54, 35, 55);
            AddSpeed(eRealm.Hibernia, eShape.CelticSpear, any, 34, 57, 35, 57);
            AddSpeed(eRealm.Hibernia, eShape.LargeWeapons, slash, 45, 55, 40, 55);
            AddSpeed(eRealm.Hibernia, eShape.LargeWeapons, crush, 47, 54, 45, 56);
            AddSpeed(eRealm.Hibernia, eShape.Staff, any, 30, 55, 30, 55);
            AddSpeed(eRealm.Hibernia, eShape.RecurveBow, any, 40, 55, 40, 55);
            AddSpeed(eRealm.Hibernia, eShape.ShortBow, any, 40, 46, 40, 46);
            AddSpeed(eRealm.Hibernia, eShape.ShieldLarge, any, 38, 48, 30, 48);
            AddSpeed(eRealm.Hibernia, eShape.ShieldMedium, any, 35, 43, 30, 43);
            AddSpeed(eRealm.Hibernia, eShape.ShieldSmall, any, 28, 31, 25, 34);

            // Albion
            AddSpeed(eRealm.Albion, eShape.ThrustMainhand, any, 22, 39, 22, 42);
            AddSpeed(eRealm.Albion, eShape.ThrustOffhand, any, 22, 33, 22, 33);
            AddSpeed(eRealm.Albion, eShape.SlashMainhand, any, 24, 41, 23, 43);
            AddSpeed(eRealm.Albion, eShape.SlashOffhand, any, 24, 32, 23, 32);
            AddSpeed(eRealm.Albion, eShape.CrushMainhand, any, 25, 42, 25, 45);
            AddSpeed(eRealm.Albion, eShape.CrushOffhand, any, 25, 34, 25, 41);
            AddSpeed(eRealm.Albion, eShape.Flexible, any, 30, 42, 30, 41);
            AddSpeed(eRealm.Albion, eShape.Twohand, thrust, 38, 53, 37, 55);
            AddSpeed(eRealm.Albion, eShape.Twohand, slash, 43, 51, 40, 60);
            AddSpeed(eRealm.Albion, eShape.Twohand, crush, 48, 55, 45, 55);
            AddSpeed(eRealm.Albion, eShape.Polearm, thrust, 44, 57, 42, 57);
            AddSpeed(eRealm.Albion, eShape.Polearm, slash, 48, 60, 45, 60);
            AddSpeed(eRealm.Albion, eShape.Polearm, crush, 56, 59, 50, 59);
            AddSpeed(eRealm.Albion, eShape.Staff, any, 30, 55, 30, 55);
            AddSpeed(eRealm.Albion, eShape.Longbow, any, 40, 55, 40, 56);
            AddSpeed(eRealm.Albion, eShape.ShortBow, any, 40, 46, 40, 46);
            AddSpeed(eRealm.Albion, eShape.Crossbow, any, 38, 42, 38, 54);
            AddSpeed(eRealm.Albion, eShape.ShieldLarge, any, 38, 48, 30, 48);
            AddSpeed(eRealm.Albion, eShape.ShieldMedium, any, 35, 43, 30, 43);
            AddSpeed(eRealm.Albion, eShape.ShieldSmall, any, 28, 31, 25, 34);

            // Midgard
            AddSpeed(eRealm.Midgard, eShape.AxeMainhand, any, 24, 42, 24, 42);
            AddSpeed(eRealm.Midgard, eShape.AxeLefthand, any, 24, 40, 24, 40);
            AddSpeed(eRealm.Midgard, eShape.AxeTwohand, any, 47, 55, 46, 57);
            AddSpeed(eRealm.Midgard, eShape.HammerMainhand, any, 28, 41, 28, 46);
            AddSpeed(eRealm.Midgard, eShape.HammerTwohand, any, 48, 54, 45, 58);
            AddSpeed(eRealm.Midgard, eShape.SwordMainhand, any, 23, 41, 23, 42);
            AddSpeed(eRealm.Midgard, eShape.SwordTwohand, any, 46, 54, 40, 57);
            AddSpeed(eRealm.Midgard, eShape.Spear, thrust, 39, 53, 39, 55);
            AddSpeed(eRealm.Midgard, eShape.Spear, slash, 43, 55, 43, 55);
            AddSpeed(eRealm.Midgard, eShape.Claws, thrust, 28, 40, 28, 40);
            AddSpeed(eRealm.Midgard, eShape.Claws, slash, 25, 38, 25, 40);
            AddSpeed(eRealm.Midgard, eShape.Staff, any, 30, 55, 30, 55);
            AddSpeed(eRealm.Midgard, eShape.CompositeBow, any, 40, 50, 40, 51);
            AddSpeed(eRealm.Midgard, eShape.ShieldLarge, any, 38, 48, 30, 48);
            AddSpeed(eRealm.Midgard, eShape.ShieldMedium, any, 35, 43, 30, 43);
            AddSpeed(eRealm.Midgard, eShape.ShieldSmall, any, 28, 31, 25, 34);
        }

        private sealed record SkinEntry(eShape Shape, eRealm Realm, int DamageType, int Model, eSkinPool Pool);

        private static readonly Dictionary<eShape, List<SkinEntry>> SkinsByShape = new();

        private static void AddSkin(int model, eSkinPool pool, eRealm realm, int damageType, params eShape[] shapes)
        {
            foreach (eShape shape in shapes)
            {
                if (!SkinsByShape.TryGetValue(shape, out List<SkinEntry> entries))
                {
                    entries = new List<SkinEntry>();
                    SkinsByShape[shape] = entries;
                }

                entries.Add(new SkinEntry(shape, realm, damageType, model, pool));
            }
        }

        private static void BuildSkinTable()
        {
            const int any = 0;
            int crush = (int)eDamageType.Crush;
            int slash = (int)eDamageType.Slash;
            int thrust = (int)eDamageType.Thrust;

            eShape[] midSword1H = { eShape.SwordMainhand };
            eShape[] midSword2H = { eShape.SwordTwohand };
            eShape[] midAxe1H = { eShape.AxeMainhand, eShape.AxeLefthand };
            eShape[] midAxe2H = { eShape.AxeTwohand };
            eShape[] midHammer1H = { eShape.HammerMainhand };
            eShape[] midHammer2H = { eShape.HammerTwohand };
            eShape[] albSlash = { eShape.SlashMainhand, eShape.SlashOffhand };
            eShape[] albCrush = { eShape.CrushMainhand, eShape.CrushOffhand };
            eShape[] albThrust = { eShape.ThrustMainhand, eShape.ThrustOffhand };
            eShape[] hibBlades = { eShape.BladesMainhand, eShape.BladesOffhand };
            eShape[] hibBlunt = { eShape.BluntMainhand, eShape.BluntOffhand };
            eShape[] hibPierce = { eShape.PiercingMainhand, eShape.PiercingOffhand };

            // Mid 1h/2h slash lines, Alb slash, Hib blades
            AddSkin(1020, eSkinPool.Si, eRealm.Midgard, any, midSword1H);
            AddSkin(1024, eSkinPool.Si, eRealm.Midgard, any, midSword1H);
            AddSkin(1018, eSkinPool.Si, eRealm.Midgard, any, midAxe1H);
            AddSkin(1030, eSkinPool.Si, eRealm.Midgard, any, midAxe2H);
            AddSkin(877, eSkinPool.Si, eRealm.Albion, any, albSlash);
            AddSkin(879, eSkinPool.Si, eRealm.Albion, any, albSlash);
            AddSkin(1013, eSkinPool.Si, eRealm.Midgard, any, midSword1H);
            AddSkin(1017, eSkinPool.Si, eRealm.Midgard, any, midSword1H);
            AddSkin(1015, eSkinPool.Si, eRealm.Midgard, any, midSword1H);
            AddSkin(1025, eSkinPool.Si, eRealm.Midgard, any, midAxe1H);
            AddSkin(1032, eSkinPool.Si, eRealm.Midgard, any, midSword2H);
            AddSkin(1033, eSkinPool.Si, eRealm.Midgard, any, midAxe2H);
            AddSkin(1035, eSkinPool.Si, eRealm.Midgard, any, midSword2H);
            AddSkin(1023, eSkinPool.Si, eRealm.Midgard, any, midAxe1H);
            AddSkin(2112, eSkinPool.Toa, eRealm.Midgard, any, midSword1H);
            AddSkin(2112, eSkinPool.Toa, eRealm.Hibernia, any, hibBlades);
            AddSkin(2112, eSkinPool.Toa, eRealm.Albion, any, albSlash);
            AddSkin(2203, eSkinPool.Toa, eRealm.Midgard, any, midSword1H);
            AddSkin(2203, eSkinPool.Toa, eRealm.Albion, any, albSlash);
            AddSkin(2203, eSkinPool.Toa, eRealm.Hibernia, any, hibBlades);
            AddSkin(2209, eSkinPool.Toa, eRealm.Midgard, any, midSword1H);
            AddSkin(2209, eSkinPool.Toa, eRealm.Hibernia, any, hibBlades);
            AddSkin(2209, eSkinPool.Toa, eRealm.Albion, any, albSlash);
            AddSkin(2195, eSkinPool.Toa, eRealm.Midgard, any, midSword1H);
            AddSkin(2195, eSkinPool.Toa, eRealm.Hibernia, any, hibBlades);
            AddSkin(2195, eSkinPool.Toa, eRealm.Albion, any, albSlash);
            AddSkin(2109, eSkinPool.Toa, eRealm.Midgard, any, midAxe1H);
            AddSkin(2109, eSkinPool.Toa, eRealm.Hibernia, any, hibBlades);
            AddSkin(2109, eSkinPool.Toa, eRealm.Albion, any, albSlash);
            AddSkin(2216, eSkinPool.Toa, eRealm.Midgard, any, midAxe1H);
            AddSkin(2216, eSkinPool.Toa, eRealm.Hibernia, any, hibBlades);
            AddSkin(2216, eSkinPool.Toa, eRealm.Albion, any, albSlash);
            AddSkin(1670, eSkinPool.Toa, eRealm.Midgard, any, midSword2H);
            AddSkin(2208, eSkinPool.Toa, eRealm.Midgard, any, midSword2H);
            AddSkin(2110, eSkinPool.Toa, eRealm.Midgard, any, midAxe2H);
            AddSkin(2196, eSkinPool.Toa, eRealm.Midgard, any, midSword2H);
            AddSkin(2217, eSkinPool.Toa, eRealm.Midgard, any, midAxe2H);

            // Alb 2H and Hib LW
            AddSkin(2662, eSkinPool.Si, eRealm.Albion, crush, eShape.Twohand);
            AddSkin(845, eSkinPool.Si, eRealm.Albion, slash, eShape.Twohand);
            AddSkin(846, eSkinPool.Si, eRealm.Albion, thrust, eShape.Twohand);
            AddSkin(844, eSkinPool.Si, eRealm.Albion, crush, eShape.Twohand);
            AddSkin(843, eSkinPool.Si, eRealm.Albion, slash, eShape.Twohand);
            AddSkin(2215, eSkinPool.Toa, eRealm.Albion, crush, eShape.Twohand);
            AddSkin(2196, eSkinPool.Toa, eRealm.Albion, slash, eShape.Twohand);
            AddSkin(2110, eSkinPool.Toa, eRealm.Albion, slash, eShape.Twohand);
            AddSkin(2217, eSkinPool.Toa, eRealm.Albion, slash, eShape.Twohand);
            AddSkin(1670, eSkinPool.Toa, eRealm.Albion, slash, eShape.Twohand);
            AddSkin(2204, eSkinPool.Toa, eRealm.Albion, slash, eShape.Twohand);
            AddSkin(2206, eSkinPool.Toa, eRealm.Albion, crush, eShape.Twohand);
            AddSkin(1670, eSkinPool.Toa, eRealm.Hibernia, slash, eShape.LargeWeapons);
            AddSkin(2208, eSkinPool.Toa, eRealm.Hibernia, slash, eShape.LargeWeapons);
            AddSkin(2110, eSkinPool.Toa, eRealm.Hibernia, slash, eShape.LargeWeapons);
            AddSkin(2196, eSkinPool.Toa, eRealm.Hibernia, slash, eShape.LargeWeapons);
            AddSkin(906, eSkinPool.Si, eRealm.Hibernia, crush, eShape.LargeWeapons);
            AddSkin(907, eSkinPool.Si, eRealm.Hibernia, slash, eShape.LargeWeapons);
            AddSkin(911, eSkinPool.Si, eRealm.Hibernia, slash, eShape.LargeWeapons);
            AddSkin(910, eSkinPool.Si, eRealm.Hibernia, slash, eShape.LargeWeapons);
            AddSkin(917, eSkinPool.Si, eRealm.Hibernia, crush, eShape.LargeWeapons);
            AddSkin(908, eSkinPool.Si, eRealm.Hibernia, crush, eShape.LargeWeapons);
            AddSkin(2206, eSkinPool.Toa, eRealm.Hibernia, crush, eShape.LargeWeapons);
            AddSkin(2204, eSkinPool.Toa, eRealm.Hibernia, slash, eShape.LargeWeapons);
            AddSkin(2215, eSkinPool.Toa, eRealm.Hibernia, crush, eShape.LargeWeapons);
            AddSkin(2217, eSkinPool.Toa, eRealm.Hibernia, slash, eShape.LargeWeapons);

            // Alb thrust and Hib pierce (1h)
            AddSkin(1807, eSkinPool.Toa, eRealm.Hibernia, any, hibPierce);
            AddSkin(1807, eSkinPool.Toa, eRealm.Albion, any, albThrust);
            AddSkin(945, eSkinPool.Si, eRealm.Hibernia, any, hibPierce);
            AddSkin(887, eSkinPool.Si, eRealm.Albion, any, albThrust);
            AddSkin(885, eSkinPool.Si, eRealm.Albion, any, albThrust);
            AddSkin(886, eSkinPool.Si, eRealm.Albion, any, albThrust);
            AddSkin(947, eSkinPool.Si, eRealm.Hibernia, any, hibPierce);
            AddSkin(942, eSkinPool.Si, eRealm.Hibernia, any, hibPierce);
            AddSkin(940, eSkinPool.Si, eRealm.Hibernia, any, hibPierce);
            AddSkin(941, eSkinPool.Si, eRealm.Hibernia, any, hibPierce);
            AddSkin(1668, eSkinPool.Toa, eRealm.Albion, any, albThrust);
            AddSkin(1668, eSkinPool.Toa, eRealm.Hibernia, any, hibPierce);

            // Mid hammers (1h and 2h), Hib blunt, Alb crush (1h)
            AddSkin(2214, eSkinPool.Toa, eRealm.Midgard, any, midHammer1H);
            AddSkin(2214, eSkinPool.Toa, eRealm.Hibernia, any, hibBlunt);
            AddSkin(2214, eSkinPool.Toa, eRealm.Albion, any, albCrush);
            AddSkin(2205, eSkinPool.Toa, eRealm.Midgard, any, midHammer1H);
            AddSkin(2205, eSkinPool.Toa, eRealm.Albion, any, albCrush);
            AddSkin(2205, eSkinPool.Toa, eRealm.Hibernia, any, hibBlunt);
            AddSkin(2198, eSkinPool.Toa, eRealm.Midgard, any, midHammer1H);
            AddSkin(2198, eSkinPool.Toa, eRealm.Hibernia, any, hibBlunt);
            AddSkin(2198, eSkinPool.Toa, eRealm.Albion, any, albCrush);
            AddSkin(1672, eSkinPool.Toa, eRealm.Midgard, any, midHammer1H);
            AddSkin(1672, eSkinPool.Toa, eRealm.Hibernia, any, hibBlunt);
            AddSkin(1672, eSkinPool.Toa, eRealm.Albion, any, albCrush);
            AddSkin(954, eSkinPool.Si, eRealm.Midgard, any, midHammer2H);
            AddSkin(950, eSkinPool.Si, eRealm.Midgard, any, midHammer2H);
            AddSkin(1012, eSkinPool.Si, eRealm.Midgard, any, midHammer1H);
            AddSkin(1016, eSkinPool.Si, eRealm.Midgard, any, midHammer1H);
            AddSkin(1026, eSkinPool.Si, eRealm.Midgard, any, midHammer1H);
            AddSkin(1028, eSkinPool.Si, eRealm.Midgard, any, midHammer2H);
            AddSkin(1031, eSkinPool.Si, eRealm.Midgard, any, midHammer2H);
            AddSkin(2215, eSkinPool.Toa, eRealm.Midgard, any, midHammer2H);
            AddSkin(2206, eSkinPool.Toa, eRealm.Midgard, any, midHammer2H);

            // Hand to hand
            AddSkin(3575, eSkinPool.Toa, eRealm.Midgard, any, eShape.Claws);
            AddSkin(971, eSkinPool.Si, eRealm.Midgard, thrust, eShape.Claws);
            AddSkin(967, eSkinPool.Si, eRealm.Midgard, slash, eShape.Claws);
            AddSkin(968, eSkinPool.Si, eRealm.Midgard, slash, eShape.Claws);
            AddSkin(972, eSkinPool.Si, eRealm.Midgard, thrust, eShape.Claws);
            AddSkin(2197, eSkinPool.Toa, eRealm.Midgard, any, eShape.Claws);

            // Scythes
            AddSkin(2111, eSkinPool.Toa, eRealm.Hibernia, any, eShape.Scythe);
            AddSkin(926, eSkinPool.Si, eRealm.Hibernia, any, eShape.Scythe);
            AddSkin(928, eSkinPool.Si, eRealm.Hibernia, any, eShape.Scythe);
            AddSkin(2213, eSkinPool.Toa, eRealm.Hibernia, any, eShape.Scythe);

            // Flexible
            AddSkin(3654, eSkinPool.Toa, eRealm.Albion, slash, eShape.Flexible);
            AddSkin(868, eSkinPool.Si, eRealm.Albion, slash, eShape.Flexible);
            AddSkin(869, eSkinPool.Si, eRealm.Albion, crush, eShape.Flexible);
            AddSkin(864, eSkinPool.Si, eRealm.Albion, crush, eShape.Flexible);
            AddSkin(3655, eSkinPool.Toa, eRealm.Albion, slash, eShape.Flexible);
            AddSkin(2119, eSkinPool.Toa, eRealm.Albion, slash, eShape.Flexible);

            // Staves
            AddSkin(1658, eSkinPool.Toa, eRealm.None, any, eShape.Staff);
            AddSkin(1166, eSkinPool.Si, eRealm.Albion, any, eShape.Staff);
            AddSkin(566, eSkinPool.Si, eRealm.Midgard, any, eShape.Staff);
            AddSkin(1173, eSkinPool.Si, eRealm.Hibernia, any, eShape.Staff);
            AddSkin(1176, eSkinPool.Si, eRealm.Hibernia, any, eShape.Staff);
            AddSkin(1179, eSkinPool.Si, eRealm.Hibernia, any, eShape.Staff);
            AddSkin(1659, eSkinPool.Toa, eRealm.None, any, eShape.Staff);
            AddSkin(1660, eSkinPool.Toa, eRealm.None, any, eShape.Staff);

            // Bows
            eShape[] allBows = { eShape.Longbow, eShape.ShortBow, eShape.RecurveBow, eShape.CompositeBow };
            AddSkin(1666, eSkinPool.Toa, eRealm.None, any, allBows);
            AddSkin(918, eSkinPool.Toa, eRealm.None, any, allBows);
            AddSkin(1667, eSkinPool.Toa, eRealm.None, any, allBows);
            AddSkin(849, eSkinPool.Si, eRealm.Albion, any, eShape.Longbow);
            AddSkin(848, eSkinPool.Si, eRealm.Albion, any, eShape.Longbow);
            AddSkin(851, eSkinPool.Si, eRealm.Albion, any, eShape.Longbow);
            AddSkin(852, eSkinPool.Si, eRealm.Albion, any, eShape.Longbow);
            AddSkin(850, eSkinPool.Si, eRealm.Albion, any, eShape.ShortBow);
            AddSkin(922, eSkinPool.Si, eRealm.Hibernia, any, eShape.ShortBow);
            AddSkin(918, eSkinPool.Si, eRealm.Hibernia, any, eShape.RecurveBow);
            AddSkin(919, eSkinPool.Si, eRealm.Hibernia, any, eShape.RecurveBow);
            AddSkin(920, eSkinPool.Si, eRealm.Hibernia, any, eShape.RecurveBow);
            AddSkin(921, eSkinPool.Si, eRealm.Hibernia, any, eShape.RecurveBow);
            AddSkin(923, eSkinPool.Si, eRealm.Hibernia, any, eShape.RecurveBow);
            AddSkin(1037, eSkinPool.Si, eRealm.Midgard, any, eShape.CompositeBow);
            AddSkin(1038, eSkinPool.Si, eRealm.Midgard, any, eShape.CompositeBow);
            AddSkin(1039, eSkinPool.Si, eRealm.Midgard, any, eShape.CompositeBow);

            // Shields
            eShape[] allShields = { eShape.ShieldSmall, eShape.ShieldMedium, eShape.ShieldLarge };
            AddSkin(1664, eSkinPool.Toa, eRealm.None, any, allShields);
            AddSkin(1110, eSkinPool.Si, eRealm.Albion, any, eShape.ShieldMedium);
            AddSkin(1107, eSkinPool.Si, eRealm.Albion, any, eShape.ShieldMedium);
            AddSkin(1122, eSkinPool.Si, eRealm.Albion, any, eShape.ShieldLarge);
            AddSkin(1125, eSkinPool.Si, eRealm.Midgard, any, eShape.ShieldSmall);
            AddSkin(1134, eSkinPool.Si, eRealm.Midgard, any, eShape.ShieldMedium);
            AddSkin(1143, eSkinPool.Si, eRealm.Midgard, any, eShape.ShieldLarge);
            AddSkin(1149, eSkinPool.Si, eRealm.Hibernia, any, eShape.ShieldSmall);
            AddSkin(1146, eSkinPool.Si, eRealm.Hibernia, any, eShape.ShieldMedium);
            AddSkin(1158, eSkinPool.Si, eRealm.Hibernia, any, eShape.ShieldLarge);
            AddSkin(1152, eSkinPool.Si, eRealm.Hibernia, any, eShape.ShieldLarge);
            AddSkin(1155, eSkinPool.Si, eRealm.Hibernia, any, eShape.ShieldLarge);
            AddSkin(2210, eSkinPool.Toa, eRealm.None, any, eShape.ShieldSmall);
            AddSkin(2211, eSkinPool.Toa, eRealm.None, any, eShape.ShieldMedium);
            AddSkin(2212, eSkinPool.Toa, eRealm.None, any, eShape.ShieldLarge);
            AddSkin(2218, eSkinPool.Toa, eRealm.None, any, eShape.ShieldSmall);
            AddSkin(2219, eSkinPool.Toa, eRealm.None, any, eShape.ShieldMedium);
            AddSkin(2220, eSkinPool.Toa, eRealm.None, any, eShape.ShieldLarge);
            AddSkin(2200, eSkinPool.Toa, eRealm.None, any, eShape.ShieldSmall);
            AddSkin(2201, eSkinPool.Toa, eRealm.None, any, eShape.ShieldMedium);
            AddSkin(2202, eSkinPool.Toa, eRealm.None, any, eShape.ShieldLarge);
            AddSkin(1665, eSkinPool.Toa, eRealm.None, any, eShape.ShieldLarge);

            // Instruments
            AddSkin(3239, eSkinPool.Toa, eRealm.Hibernia, any, eShape.Instrument);
            AddSkin(3688, eSkinPool.Toa, eRealm.None, any, eShape.Instrument);
            AddSkin(3280, eSkinPool.Toa, eRealm.Albion, any, eShape.Instrument);

            // Spears and polearms
            AddSkin(2191, eSkinPool.Toa, eRealm.Midgard, any, eShape.Spear);
            AddSkin(2191, eSkinPool.Toa, eRealm.Albion, slash, eShape.Polearm);
            AddSkin(2191, eSkinPool.Toa, eRealm.Albion, thrust, eShape.Polearm);
            AddSkin(2191, eSkinPool.Toa, eRealm.Hibernia, any, eShape.CelticSpear);
            AddSkin(1036, eSkinPool.Si, eRealm.Midgard, any, eShape.Spear);
            AddSkin(958, eSkinPool.Si, eRealm.Midgard, any, eShape.Spear);
            AddSkin(873, eSkinPool.Si, eRealm.Albion, slash, eShape.Polearm);
            AddSkin(870, eSkinPool.Si, eRealm.Albion, crush, eShape.Polearm);
            AddSkin(875, eSkinPool.Si, eRealm.Albion, crush, eShape.Polearm);
            AddSkin(874, eSkinPool.Si, eRealm.Albion, slash, eShape.Polearm);
            AddSkin(872, eSkinPool.Si, eRealm.Albion, slash, eShape.Polearm);
            AddSkin(872, eSkinPool.Si, eRealm.Albion, thrust, eShape.Polearm);
            AddSkin(939, eSkinPool.Si, eRealm.Hibernia, any, eShape.CelticSpear);
            AddSkin(937, eSkinPool.Si, eRealm.Hibernia, any, eShape.CelticSpear);
            AddSkin(938, eSkinPool.Si, eRealm.Hibernia, any, eShape.CelticSpear);
            AddSkin(936, eSkinPool.Si, eRealm.Hibernia, any, eShape.CelticSpear);
            AddSkin(935, eSkinPool.Si, eRealm.Hibernia, any, eShape.CelticSpear);
            AddSkin(934, eSkinPool.Si, eRealm.Hibernia, any, eShape.CelticSpear);
            AddSkin(933, eSkinPool.Si, eRealm.Hibernia, any, eShape.CelticSpear);
            AddSkin(1661, eSkinPool.Toa, eRealm.Midgard, any, eShape.Spear);
            AddSkin(1661, eSkinPool.Toa, eRealm.Albion, slash, eShape.Polearm);
            AddSkin(1661, eSkinPool.Toa, eRealm.Albion, thrust, eShape.Polearm);
            AddSkin(1661, eSkinPool.Toa, eRealm.Hibernia, any, eShape.CelticSpear);

            // Helms
            AddSkin(1282, eSkinPool.Si, eRealm.Hibernia, any, eShape.Helm);
            AddSkin(1288, eSkinPool.Si, eRealm.Hibernia, any, eShape.Helm);
            AddSkin(1283, eSkinPool.Si, eRealm.Midgard, any, eShape.Helm);
            AddSkin(1289, eSkinPool.Si, eRealm.Midgard, any, eShape.Helm);
            AddSkin(1287, eSkinPool.Si, eRealm.Albion, any, eShape.Helm);
            AddSkin(1284, eSkinPool.Si, eRealm.Albion, any, eShape.Helm);
        }
    }
}
