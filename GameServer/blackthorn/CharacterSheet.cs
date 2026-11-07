using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.PropertyCalc;

namespace DOL.GS
{
    /// <summary>
    /// The numbers the BTUI Character window shows: attributes split the way the
    /// game's own stats packet splits them (base, item bonus up to its cap, buffs,
    /// realm abilities), the nine resists, and a short combat summary.
    /// Built on the game loop; serialized by whoever sends it.
    /// </summary>
    public sealed class CharacterSheetDto
    {
        public string name { get; set; }
        public int level { get; set; }
        public string className { get; set; }
        public string raceName { get; set; }
        public int realm { get; set; }
        public string realmTitle { get; set; }
        public int realmLevel { get; set; }
        public string guildName { get; set; }
        public List<CharacterSheetAttributeDto> attributes { get; set; }
        public List<CharacterSheetResistDto> resists { get; set; }
        public CharacterSheetCombatDto combat { get; set; }
        public CharacterSheetFigureDto figure { get; set; }
        public List<CharacterSheetBonusDto> bonuses { get; set; }
        public int championLevel { get; set; }
        // Saddlebags: a horse item worn and which bags are unlocked (eHorseSaddleBag bits).
        public bool hasHorse { get; set; }
        public int activeSaddleBags { get; set; }
        // Specialisation levels (trained), for the Skills tab's group headers.
        public List<CharacterSheetSpecDto> specs { get; set; }
        // When it was built (Unix ms; survives a server restart, unlike game loop time): the window keeps the newer of a pushed sheet and one it read.
        public long builtAt { get; set; }
    }

    /// <summary>
    /// One magic bonus summed over the worn items (ItemBonus), with the cap the server's property calculator holds it
    /// to (0 when it has none). Stats and resists are left out: the Attributes and Resistances panels show them.
    /// </summary>
    public sealed class CharacterSheetSpecDto
    {
        public string key { get; set; }
        public string name { get; set; }
        public int level { get; set; }
    }

    public sealed class CharacterSheetBonusDto
    {
        public int key { get; set; }
        public string name { get; set; }
        public string group { get; set; }
        public int value { get; set; }
        public int cap { get; set; }
    }

    /// <summary>
    /// What the doll's 3D figure needs, in the shapes the client gets them: the model and face bytes of
    /// PlayerCreate, and per worn item the InventoryUpdate model, extension and texture (dye below 256, else emblem).
    /// </summary>
    public sealed class CharacterSheetFigureDto
    {
        public int model { get; set; }
        public int[] face { get; set; }
        public bool vampiir { get; set; }
        public bool hoodUp { get; set; }
        public bool cloakHidden { get; set; }
        public bool helmHidden { get; set; }
        public int visibleWeapons { get; set; }
        public List<CharacterSheetFigureItemDto> items { get; set; }
    }

    public sealed class CharacterSheetFigureItemDto
    {
        public int slot { get; set; }
        public int model { get; set; }
        public int color { get; set; }
        public int extension { get; set; }
        public int emblem { get; set; }
    }

    public sealed class CharacterSheetAttributeDto
    {
        public string key { get; set; }
        public string name { get; set; }
        public int total { get; set; }
        public int baseValue { get; set; }
        // Raw item bonus and the cap it counts up to (as in the game's stats packet).
        public int item { get; set; }
        public int itemCap { get; set; }
        public int buff { get; set; }
        public int ability { get; set; }
        public bool manaStat { get; set; }
    }

    public sealed class CharacterSheetResistDto
    {
        public string key { get; set; }
        public string name { get; set; }
        public int total { get; set; }
        public int item { get; set; }
        public int itemCap { get; set; }
        public int buff { get; set; }
        public int racial { get; set; }
    }

    public sealed class CharacterSheetCombatDto
    {
        public int maxHealth { get; set; }
        public int maxMana { get; set; }
        public int maxEndurance { get; set; }
        public int armorFactor { get; set; }
        public int weaponSkill { get; set; }
        public double weaponDamage { get; set; }
        public double meleeSpeed { get; set; }
        public string activeWeapon { get; set; }
        public int inventoryWeight { get; set; }
        public int maxCarryingCapacity { get; set; }
        public int constitutionLost { get; set; }
        // Percentages. Defences are the base chances /targetstats shows (property / 10).
        public double evade { get; set; }
        public double parry { get; set; }
        public double block { get; set; }
        public int critMelee { get; set; }
        public int critSpell { get; set; }
        public int critHeal { get; set; }
        public double meleeHaste { get; set; }
        public double castSpeed { get; set; }
        public int spellDamage { get; set; }
        public int styleDamage { get; set; }
        public int meleeDamage { get; set; }
        public int spellRange { get; set; }
    }

    public static class CharacterSheet
    {
        /// <summary>What the doll's figure takes from one worn item (CharacterSheetFigureItemDto without the slot).</summary>
        public readonly record struct FigureKey(int Model, int Color, int Extension, int Emblem);

        /// <summary>The worn slots the figure shows: the weapons and the armour, cloak included.</summary>
        public static bool IsFigureSlot(int slot) =>
            (slot >= (int) eInventorySlot.RightHandWeapon && slot <= (int) eInventorySlot.DistanceWeapon)
            || (slot >= (int) eInventorySlot.HeadArmor && slot <= (int) eInventorySlot.Mythical);

        // PacketLib1124 SendLivingEquipmentUpdate / InventoryUpdate: an emblem replaces the colour
        public static FigureKey FigureKeyOf(DbInventoryItem item) =>
            new(item.Model & 0x1FFF, item.Emblem != 0 ? item.Emblem : item.Color, item.Extension, item.Emblem);

        private static readonly (eStat stat, string key, string name)[] Stats =
        [
            (eStat.STR, "str", "Strength"),
            (eStat.CON, "con", "Constitution"),
            (eStat.DEX, "dex", "Dexterity"),
            (eStat.QUI, "qui", "Quickness"),
            (eStat.INT, "int", "Intelligence"),
            (eStat.PIE, "pie", "Piety"),
            (eStat.EMP, "emp", "Empathy"),
            (eStat.CHR, "cha", "Charisma"),
        ];

        private static readonly (eResist resist, string key, string name)[] Resists =
        [
            (eResist.Crush, "crush", "Crush"),
            (eResist.Slash, "slash", "Slash"),
            (eResist.Thrust, "thrust", "Thrust"),
            (eResist.Heat, "heat", "Heat"),
            (eResist.Cold, "cold", "Cold"),
            (eResist.Matter, "matter", "Matter"),
            (eResist.Body, "body", "Body"),
            (eResist.Spirit, "spirit", "Spirit"),
            (eResist.Energy, "energy", "Energy"),
        ];

        private static eProperty CapBonusFor(eStat stat) => stat switch
        {
            eStat.STR => eProperty.StrCapBonus,
            eStat.DEX => eProperty.DexCapBonus,
            eStat.CON => eProperty.ConCapBonus,
            eStat.QUI => eProperty.QuiCapBonus,
            eStat.INT => eProperty.IntCapBonus,
            eStat.PIE => eProperty.PieCapBonus,
            eStat.CHR => eProperty.ChaCapBonus,
            eStat.EMP => eProperty.EmpCapBonus,
            _ => eProperty.Undefined,
        };

        /// <summary>
        /// The item bonus caps the property calculators apply (propertycalc/*): 0 = none applied there.
        /// </summary>
        private static int BonusCap(GamePlayer player, eProperty p, int statCapBonusCap)
        {
            int level = player.Level;
            if (p >= eProperty.StrCapBonus && p <= eProperty.AcuCapBonus) return statCapBonusCap;
            if (p >= eProperty.ResCapBonus_First && p <= eProperty.ResCapBonus_Last) return 5;
            if (IsSkillBonus(p)) return level / 5 + 1;
            if (IsFocusBonus(p)) return 50;
            return p switch
            {
                eProperty.MaxHealthCapBonus => level * 4,
                eProperty.PowerPoolCapBonus => level,
                eProperty.MaxHealth => level * 4 + Math.Min(player.ItemBonus[eProperty.MaxHealthCapBonus], level * 4),
                eProperty.MaxMana => level / 2 + 1,
                eProperty.PowerPool => level / 2 + Math.Min(player.ItemBonus[eProperty.PowerPoolCapBonus], level),
                eProperty.ArmorFactor => level,
                eProperty.MeleeSpeed or eProperty.ArcherySpeed or eProperty.CastingSpeed or eProperty.MeleeDamage
                    or eProperty.RangedDamage or eProperty.StyleDamage or eProperty.SpellDamage or eProperty.SpellRange
                    or eProperty.ArcheryRange or eProperty.SpellLevel or eProperty.RealmPoints or eProperty.BountyPoints
                    or eProperty.XpPoints => 10,
                eProperty.BuffEffectiveness or eProperty.DebuffEffectiveness or eProperty.HealingEffectiveness
                    or eProperty.SpellDuration or eProperty.ArcaneSyphon => 25,
                eProperty.Fatigue => 15,
                _ => 0,
            };
        }

        private static bool IsSkillBonus(eProperty p) =>
            (p >= eProperty.Skill_First && p <= eProperty.Skill_Last) || p is eProperty.AllMagicSkills or eProperty.AllMeleeWeaponSkills
                or eProperty.AllDualWieldingSkills or eProperty.AllArcherySkills or eProperty.AllSkills;

        private static bool IsFocusBonus(eProperty p) =>
            (p >= eProperty.Focus_Darkness && p <= eProperty.Focus_Arboreal)
            || (p >= eProperty.Focus_EtherealShriek && p <= eProperty.Focus_Witchcraft)
            || p == eProperty.AllFocusLevels;

        private static string BonusGroup(eProperty p)
        {
            if ((p >= eProperty.StatCapBonus_First && p <= eProperty.StatCapBonus_Last)
                || (p >= eProperty.MythicalStatCapBonus_First && p <= eProperty.MythicalStatCapBonus_Last)
                || (p >= eProperty.ResCapBonus_First && p <= eProperty.ResCapBonus_Last))
                return "Cap increases";
            if (IsSkillBonus(p))
                return "Skills";
            if (IsFocusBonus(p))
                return "Focus";
            if (p is eProperty.MaxHealth or eProperty.MaxMana or eProperty.PowerPool or eProperty.ArmorFactor)
                return "Health, power and armour";
            if ((p >= eProperty.ToABonus_First && p <= eProperty.ToABonus_Last) || p is eProperty.MeleeSpeed or eProperty.MeleeDamage
                or eProperty.RangedDamage or eProperty.SpellRange or eProperty.ArcheryRange or eProperty.SpellLevel or eProperty.ArcaneSyphon)
                return "Magic";
            return "Other";
        }

        private static List<CharacterSheetBonusDto> BuildBonuses(GamePlayer player, int statCapBonusCap)
        {
            var bonuses = new List<CharacterSheetBonusDto>();
            for (int i = 1; i <= (int) eProperty.MaxProperty; i++)
            {
                eProperty p = (eProperty) i;
                // Shown by the Attributes / Resistances panels (acuity is folded into the mana stat there).
                if ((p >= eProperty.Stat_First && p <= eProperty.Stat_Last) || (p >= eProperty.Resist_First && p <= eProperty.Resist_Last)
                    || p == eProperty.Acuity)
                    continue;
                int value = player.ItemBonus[p];
                if (value == 0)
                    continue;
                bonuses.Add(new CharacterSheetBonusDto
                {
                    key = i,
                    name = SkillBase.GetPropertyName(p),
                    group = BonusGroup(p),
                    value = value,
                    cap = BonusCap(player, p, statCapBonusCap),
                });
            }
            return bonuses;
        }

        /// <summary>Mirrors PacketLib175.SendCharStatsUpdate / SendCharResistsUpdate so the numbers agree with the classic window.</summary>
        public static CharacterSheetDto Build(GamePlayer player)
        {
            int level = player.Level;
            int itemCapBase = (int) (level * 1.5);
            int bonusCap = level / 2 + 1;
            var characterClass = player.CharacterClass;
            bool acuity = StatCalculator.ShouldApplyAcuityBonus(characterClass);

            var attributes = new List<CharacterSheetAttributeDto>(Stats.Length);
            foreach (var (stat, key, name) in Stats)
            {
                eProperty property = (eProperty) stat;
                bool manaStat = stat == characterClass.ManaStat;

                int cap = itemCapBase;
                eProperty capBonus = CapBonusFor(stat);
                if (capBonus != eProperty.Undefined)
                    cap += player.ItemBonus[capBonus];
                if (manaStat)
                    cap += player.ItemBonus[eProperty.AcuCapBonus];
                cap = Math.Min(cap, itemCapBase + bonusCap);

                int baseValue = player.GetBaseStat(stat);
                if (stat == eStat.CON)
                    baseValue -= player.TotalConstitutionLostAtDeath;

                int abilityBonus = player.AbilityBonus[property];
                int acuityItemBonus = 0;
                if (manaStat && acuity)
                {
                    abilityBonus += player.AbilityBonus[eProperty.Acuity];
                    if (characterClass.ClassType is not eClassType.PureTank)
                        acuityItemBonus = player.ItemBonus[eProperty.Acuity];
                }

                int total = player.GetModified(property);
                int item = player.ItemBonus[property] + acuityItemBonus;
                int buff = total - baseValue - abilityBonus - Math.Min(cap, item);

                attributes.Add(new CharacterSheetAttributeDto
                {
                    key = key,
                    name = name,
                    total = total,
                    baseValue = baseValue,
                    item = item,
                    itemCap = cap,
                    buff = buff,
                    ability = abilityBonus,
                    manaStat = manaStat,
                });
            }

            int resistCap = (level >> 1) + 1;
            var resists = new List<CharacterSheetResistDto>(Resists.Length);
            foreach (var (resist, key, name) in Resists)
            {
                eProperty property = (eProperty) resist;
                resists.Add(new CharacterSheetResistDto
                {
                    key = key,
                    name = name,
                    total = player.GetModified(property),
                    item = player.ItemBonus[property],
                    itemCap = resistCap,
                    buff = player.GetModifiedFromBuffs(property),
                    racial = SkillBase.GetRaceResist(player.Race, resist),
                });
            }

            var weapon = player.ActiveWeapon;
            double meleeSpeed = 0;
            double weaponDamage = 0;
            if (weapon != null)
            {
                try
                {
                    meleeSpeed = Math.Round(player.AttackSpeed(weapon) / 1000.0, 2);
                    weaponDamage = Math.Round(player.WeaponDamage(weapon), 2);
                }
                catch
                {
                    // A weapon the attack component cannot rate yet (no target, odd object type) leaves these blank.
                }
            }

            var figureItems = new List<CharacterSheetFigureItemDto>();
            foreach (DbInventoryItem item in player.Inventory.EquippedItems)
            {
                int slot = item.SlotPosition;
                if (!IsFigureSlot(slot))
                    continue;
                FigureKey look = FigureKeyOf(item);
                figureItems.Add(new CharacterSheetFigureItemDto
                {
                    slot = slot,
                    model = look.Model,
                    color = look.Color,
                    extension = look.Extension,
                    emblem = look.Emblem,
                });
            }

            var figure = new CharacterSheetFigureDto
            {
                model = player.Model,
                // PlayerCreate's face bytes, in its order (PacketLib1124.SendPlayerCreate)
                face =
                [
                    player.GetFaceAttribute(eCharFacePart.EyeSize),
                    player.GetFaceAttribute(eCharFacePart.LipSize),
                    player.GetFaceAttribute(eCharFacePart.MoodType),
                    player.GetFaceAttribute(eCharFacePart.EyeColor),
                    player.GetFaceAttribute(eCharFacePart.HairColor),
                    player.GetFaceAttribute(eCharFacePart.FaceType),
                    player.GetFaceAttribute(eCharFacePart.HairStyle),
                ],
                vampiir = characterClass.ID == (int) eCharacterClass.Vampiir,
                hoodUp = player.IsCloakHoodUp,
                cloakHidden = player.IsCloakInvisible,
                helmHidden = player.IsHelmInvisible,
                visibleWeapons = player.VisibleActiveWeaponSlots,
                items = figureItems,
            };

            return new CharacterSheetDto
            {
                builtAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                bonuses = BuildBonuses(player, bonusCap),
                championLevel = player.ChampionLevel,
                hasHorse = player.Inventory.GetItem(eInventorySlot.Horse) != null,
                activeSaddleBags = player.ActiveSaddleBags,
                specs = player.GetSpecList()
                    .Where(spec => spec != null && spec.Trainable)
                    .Select(spec => new CharacterSheetSpecDto { key = spec.KeyName, name = spec.Name, level = spec.Level })
                    .ToList(),
                name = player.Name,
                level = level,
                className = characterClass.Name,
                raceName = player.RaceName,
                realm = (int) player.Realm,
                realmTitle = player.RealmRankTitle(player.Client?.Account?.Language),
                realmLevel = player.RealmLevel,
                guildName = player.GuildName,
                attributes = attributes,
                resists = resists,
                combat = new CharacterSheetCombatDto
                {
                    maxHealth = player.MaxHealth,
                    maxMana = player.MaxMana,
                    maxEndurance = player.MaxEndurance,
                    armorFactor = player.EffectiveOverallAF,
                    weaponSkill = player.GetDisplayedWeaponSkill(),
                    weaponDamage = weaponDamage,
                    meleeSpeed = meleeSpeed,
                    activeWeapon = weapon?.Name,
                    inventoryWeight = player.Inventory.InventoryWeight,
                    maxCarryingCapacity = player.MaxCarryingCapacity,
                    constitutionLost = player.TotalConstitutionLostAtDeath,
                    evade = Math.Round(player.GetModified(eProperty.EvadeChance) / 10.0, 1),
                    parry = Math.Round(player.GetModified(eProperty.ParryChance) / 10.0, 1),
                    block = Math.Round(player.GetModified(eProperty.BlockChance) / 10.0, 1),
                    critMelee = player.GetModified(eProperty.CriticalMeleeHitChance),
                    critSpell = player.GetModified(eProperty.CriticalSpellHitChance),
                    critHeal = player.GetModified(eProperty.CriticalHealHitChance),
                    // AttackSpeedPercentCalculator: (100 - haste%) * 10
                    meleeHaste = Math.Round(100 - player.GetModified(eProperty.MeleeSpeed) / 10.0, 1),
                    castSpeed = Math.Round(100 - player.GetModified(eProperty.CastingSpeed) / 10.0, 1),
                    spellDamage = player.GetModified(eProperty.SpellDamage),
                    styleDamage = player.GetModified(eProperty.StyleDamage),
                    meleeDamage = player.GetModified(eProperty.MeleeDamage),
                    // SpellRangePercentCalculator: 100 + bonus - debuff
                    spellRange = player.GetModified(eProperty.SpellRange) - 100,
                },
                figure = figure,
            };
        }
    }
}
