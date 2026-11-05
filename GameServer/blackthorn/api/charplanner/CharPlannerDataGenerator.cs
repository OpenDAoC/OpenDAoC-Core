using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using DOL.Database;
using DOL.GS.RealmAbilities;

namespace DOL.GS
{
    /// <summary>
    /// Builds the character-planner payload that used to be written by the
    /// blackthorn-website gen_charplandata script.
    /// </summary>
    internal sealed class CharPlannerDataGenerator
    {
        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(typeof(CharPlannerDataGenerator));
        private static readonly IconResolver Icons = IconResolver.Load();
        private static readonly Lazy<CharPlannerDataGenerator> Shared =
            new(() => new CharPlannerDataGenerator());
        private static readonly ConcurrentDictionary<int, Lazy<CharPlannerClassData>> CachedResults = new();

        private readonly List<DbClassXSpecialization> _allClassSpecializations;
        private readonly List<DbSpecialization> _allSpecializations;
        private readonly List<DbAbility> _allAbilities;
        private readonly List<DbSpecXAbility> _allSpecAbilities;
        private readonly List<DbSpellLine> _allSpellLines;
        private readonly List<DbLineXSpell> _allLineSpells;
        private readonly List<DbStyle> _allStyles;
        private readonly List<DbStyleXSpell> _allStyleSpells;
        private readonly List<DbSpell> _allSpells;
        private readonly List<DbNpcTemplate> _allNpcTemplates;
        private readonly List<DbClassXRealmAbility> _allClassRealmAbilities;

        private CharPlannerDataGenerator()
        {
            // These are deliberately bulk loads. The endpoint is a cold/static
            // data path, and using one collection per table also avoids walking
            // the database repeatedly for every spell, style, or ability.
            _allClassSpecializations = GameServer.Database.SelectAllObjects<DbClassXSpecialization>().ToList();
            _allSpecializations = GameServer.Database.SelectAllObjects<DbSpecialization>().ToList();
            _allAbilities = GameServer.Database.SelectAllObjects<DbAbility>().ToList();
            _allSpecAbilities = GameServer.Database.SelectAllObjects<DbSpecXAbility>().ToList();
            _allSpellLines = GameServer.Database.SelectAllObjects<DbSpellLine>()
                .OrderBy(line => line.IsBaseLine)
                .ToList();
            _allLineSpells = GameServer.Database.SelectAllObjects<DbLineXSpell>()
                .Where(lineSpell => !string.Equals(lineSpell.LineName, "Item Effects", StringComparison.Ordinal))
                .ToList();
            _allStyles = GameServer.Database.SelectAllObjects<DbStyle>()
                .OrderBy(style => style.SpecLevelRequirement)
                .ToList();
            _allStyleSpells = GameServer.Database.SelectAllObjects<DbStyleXSpell>().ToList();
            _allSpells = GameServer.Database.SelectAllObjects<DbSpell>().ToList();
            _allNpcTemplates = GameServer.Database.SelectAllObjects<DbNpcTemplate>().ToList();
            _allClassRealmAbilities = GameServer.Database.SelectAllObjects<DbClassXRealmAbility>().ToList();
        }

        public static CharPlannerClassData Generate(int classId)
        {
            if (GameServer.Database == null)
                return null;

            Lazy<CharPlannerClassData> cachedResult = CachedResults.GetOrAdd(
                classId,
                requestedClassId => new Lazy<CharPlannerClassData>(
                    () => Shared.Value.GenerateForClass(requestedClassId)));
            return cachedResult.Value;
        }

        private CharPlannerClassData GenerateForClass(int classId)
        {
            List<DbClassXSpecialization> classSpecializations = _allClassSpecializations
                .Where(classSpec => classSpec.ClassID == classId)
                .Where(classSpec => classSpec.LevelAcquired != -1000 && classSpec.LevelAcquired != -100)
                .Where(classSpec => !classSpec.SpecKeyName.EndsWith("Career", StringComparison.Ordinal))
                .ToList();

            if (classSpecializations.Count == 0)
                return null;

            ICharacterClass characterClass = ScriptMgr.FindCharacterClass(classId);
            string className = characterClass?.Name ?? "Unknown";

            CharPlannerClassData result = new()
            {
                name = className,
                realm = GetClassRealm(classId),
                playableRaces = characterClass?.EligibleRaces?.Select(race => race.ID.ToString()).ToList() ?? new List<string>(),
                classId = classId,
                specs = new List<CharPlannerSpecData>(),
                specMultiplier = characterClass?.SpecPointsMultiplier > 0 ? characterClass.SpecPointsMultiplier : 10,
                realmAbilities = new List<CharPlannerRealmAbilityData>(),
                // This intentionally matches the website generator, which
                // always wrote false for a generated class payload.
                isBaseClass = false
            };

            foreach (DbClassXSpecialization classSpecialization in classSpecializations)
            {
                List<CharPlannerSpecData> specializationLines = BuildSpecializationLines(classSpecialization);
                result.specs.AddRange(specializationLines);
            }

            AddSpellGroups(result);
            AddStyleGroups(result);
            AddBaseAbilities(result);
            AddRealmAbilities(result);

            SortSpecs(result);
            // The website applied this final stable base-line sort after its
            // custom ordering pass. Keep it separate so the custom ordering
            // still determines the relative order within each bucket.
            result.specs = result.specs
                .OrderByDescending(spec => IsTrue(spec.isBaseLine))
                .ToList();
            result.specGroups = BuildSpecGroups(result.specs);
            return result;
        }

        private List<CharPlannerSpecData> BuildSpecializationLines(DbClassXSpecialization classSpecialization)
        {
            List<CharPlannerSpecData> lines = new();
            List<DbSpecialization> specializations = _allSpecializations
                .Where(specialization => string.Equals(specialization.KeyName, classSpecialization.SpecKeyName, StringComparison.Ordinal))
                .ToList();

            foreach (DbSpecialization specialization in specializations)
            {
                List<DbSpellLine> spellLines = _allSpellLines
                    .Where(line => string.Equals(line.Spec, specialization.KeyName, StringComparison.Ordinal))
                    .Where(line => line.ClassIDHint == 0 || line.ClassIDHint == classSpecialization.ClassID)
                    .ToList();

                // If a class-specific line exists for the same spec/baseline
                // pair, hide the generic line, just as the TypeScript script did.
                spellLines = spellLines
                    .Where(line => line.ClassIDHint > 0 || !spellLines.Any(other =>
                        string.Equals(other.Spec, line.Spec, StringComparison.Ordinal)
                        && other.IsBaseLine == line.IsBaseLine
                        && other.ClassIDHint > 0))
                    .Where(line => !line.KeyName.StartsWith("HybridArchery", StringComparison.Ordinal))
                    .ToList();

                if (spellLines.Count > 0)
                {
                    foreach (DbSpellLine line in spellLines)
                    {
                        List<int> spellIds = _allLineSpells
                            .Where(lineSpell => string.Equals(lineSpell.LineName, line.KeyName, StringComparison.Ordinal))
                            .Select(lineSpell => lineSpell.SpellID)
                            .ToList();

                        lines.Add(new CharPlannerSpecData
                        {
                            keyName = line.KeyName,
                            name = line.IsBaseLine ? line.Spec : line.Name,
                            spellIds = spellIds,
                            styleIds = new List<int>(),
                            abilities = new List<CharPlannerAbilityData>(),
                            groups = new List<CharPlannerGroupData>(),
                            groupName = line.Spec,
                            // better-sqlite3 returned the database integer for
                            // this field, so keep that shape for DB-backed lines.
                            isBaseLine = line.IsBaseLine ? 1 : 0
                        });
                    }
                }
                else
                {
                    List<DbSpecXAbility> classAbilities = _allSpecAbilities
                        .Where(ability => string.Equals(ability.Spec, specialization.KeyName, StringComparison.Ordinal)
                            && ability.ClassId == classSpecialization.ClassID)
                        .OrderBy(ability => ability.SpecLevel)
                        .ThenBy(ability => ability.AbilityLevel)
                        .ToList();

                    List<CharPlannerAbilityData> abilities = new();
                    foreach (DbSpecXAbility classAbility in classAbilities)
                    {
                        DbAbility ability = FindAbility(classAbility.AbilityKey);
                        if (ability == null)
                            continue;

                        abilities.Add(new CharPlannerAbilityData
                        {
                            key = classAbility.AbilityKey,
                            name = ReplaceAbilityLevel(ability.Name, classAbility.AbilityLevel),
                            description = ability.Description,
                            level = classAbility.AbilityLevel,
                            specLevel = classAbility.SpecLevel
                        });
                    }

                    lines.Add(new CharPlannerSpecData
                    {
                        keyName = specialization.KeyName,
                        name = specialization.KeyName,
                        spellIds = new List<int>(),
                        styleIds = new List<int>(),
                        abilities = abilities,
                        groups = new List<CharPlannerGroupData>(),
                        isBaseLine = false,
                        groupName = string.Empty
                    });
                }
            }

            return lines;
        }

        private void AddSpellGroups(CharPlannerClassData classData)
        {
            foreach (CharPlannerSpecData spec in classData.specs)
            {
                List<SpellGroup> groups = new();

                foreach (DbSpell spell in _allSpells)
                {
                    if (!spec.spellIds.Contains(spell.SpellID))
                        continue;

                    string key = GetSpellTypeName(spell, classData.classId, 0);
                    SpellGroup group = groups.FirstOrDefault(existing => string.Equals(existing.Key, key, StringComparison.Ordinal));
                    if (group == null)
                    {
                        group = new SpellGroup(key);
                        groups.Add(group);
                    }

                    group.Spells.Add(spell);
                }

                foreach (SpellGroup spellGroup in groups)
                {
                    List<CharPlannerSpellData> spells = new();
                    foreach (DbSpell spell in spellGroup.Spells)
                    {
                        CharPlannerSpellData outputSpell = ToSpellData(spell, spec.keyName, classData.classId);
                        if (outputSpell.friendlyName.StartsWith("Null", StringComparison.Ordinal))
                            continue;

                        spells.Add(outputSpell);
                    }

                    StableSortSpellsByLevel(spells);
                    if (spellGroup.Key.StartsWith("Null", StringComparison.Ordinal))
                        continue;

                    spec.groups.Add(new CharPlannerGroupData
                    {
                        key = spellGroup.Key,
                        spells = spells,
                        styles = new List<CharPlannerStyleData>(),
                        abilities = new List<CharPlannerAbilityData>()
                    });
                }

                List<CharPlannerAbilityData> abilities = spec.abilities;
                List<string> abilityKeys = new();
                foreach (CharPlannerAbilityData ability in abilities)
                {
                    if (!abilityKeys.Contains(ability.key))
                        abilityKeys.Add(ability.key);
                }

                foreach (string key in abilityKeys)
                {
                    List<CharPlannerAbilityData> groupedAbilities = abilities
                        .Where(ability => string.Equals(ability.key, key, StringComparison.Ordinal))
                        .OrderBy(ability => ability.specLevel)
                        .ToList();

                    spec.groups.Add(new CharPlannerGroupData
                    {
                        key = key,
                        spells = new List<CharPlannerSpellData>(),
                        styles = new List<CharPlannerStyleData>(),
                        abilities = groupedAbilities
                    });
                }
            }
        }

        private CharPlannerSpellData ToSpellData(DbSpell spell, string lineName, int classId)
        {
            CharPlannerSpellData result = new()
            {
                name = spell.Name,
                value = spell.Value,
                spellId = spell.SpellID,
                iconId = spell.Icon,
                description = spell.Description,
                subSpellID = spell.SubSpellID,
                target = spell.Target,
                range = spell.Range,
                recastDelay = spell.RecastDelay,
                duration = spell.Duration,
                castTime = spell.CastTime,
                damage = spell.Damage,
                damageType = spell.DamageType,
                frequency = spell.Frequency,
                type = spell.Type,
                power = spell.Power,
                effectGroup = spell.EffectGroup,
                radius = spell.Radius,
                objectType = "Spell",
                friendlyName = GetSpellTypeName(spell, classId, 0),
                icon = Icons.ResolveSpell(spell.Icon)
            };

            DbLineXSpell lineSpell = _allLineSpells.FirstOrDefault(candidate =>
                candidate.SpellID == spell.SpellID
                && string.Equals(candidate.LineName, lineName, StringComparison.Ordinal));
            if (lineSpell != null)
                result.level = lineSpell.Level;

            if (classId == (int)eCharacterClass.Animist && string.Equals(spell.Type, "Bomber", StringComparison.Ordinal))
            {
                DbSpell subSpell = _allSpells.FirstOrDefault(candidate => candidate.SpellID == spell.SubSpellID);
                if (subSpell != null)
                {
                    result.damage = subSpell.Damage;
                    result.value = subSpell.Value;
                    result.duration = subSpell.Duration;
                }
            }

            if (classId == (int)eCharacterClass.Animist &&
                (spell.Type == "SummonAnimistFnF" || spell.Type == "SummonAnimistPet"))
            {
                // Turrets cast the first valid template spell; FnF turrets use
                // the summon subspell only when the template has no spells.
                List<DbNpcTemplate> templates = _allNpcTemplates.Where(candidate => candidate.TemplateId == spell.LifeDrainReturn && candidate.TemplateId > 0).ToList();
                // The server chooses randomly when a template ID has multiple rows.
                // Do not present one variant as though it were guaranteed.
                DbNpcTemplate template = templates.Count == 1 ? templates[0] : null;
                DbSpell petSpell = null;
                if (!string.IsNullOrEmpty(template?.Spells))
                {
                    foreach (string token in template.Spells.Split(';'))
                    {
                        if (int.TryParse(token, out int id))
                            petSpell = _allSpells.FirstOrDefault(candidate => candidate.SpellID == id);
                        if (petSpell != null)
                            break;
                    }
                }
                if (template != null && petSpell == null && spell.Type == "SummonAnimistFnF")
                    petSpell = _allSpells.FirstOrDefault(candidate => candidate.SpellID == spell.SubSpellID && candidate.SpellID > 0);
                if (petSpell != null)
                    result.petSpell = new CharPlannerPetSpellData { name = petSpell.Name, type = petSpell.Type, duration = petSpell.Duration, damage = petSpell.Damage, damageType = petSpell.DamageType, value = petSpell.Value, range = petSpell.Range, castTime = petSpell.CastTime };
            }

            return result;
        }

        private void AddStyleGroups(CharPlannerClassData classData)
        {
            List<CharPlannerStyleData> classStyles = _allStyles
                .Where(style => style.ClassId == classData.classId)
                .Select(ToStyleData)
                .ToList();

            foreach (CharPlannerStyleData style in classStyles)
            {
                CharPlannerSpecData existingSpec = classData.specs.FirstOrDefault(spec =>
                    string.Equals(spec.keyName, style.specKeyName, StringComparison.Ordinal));
                if (existingSpec == null)
                {
                    existingSpec = new CharPlannerSpecData
                    {
                        keyName = style.specKeyName,
                        spellIds = new List<int>(),
                        styleIds = new List<int>(),
                        abilities = new List<CharPlannerAbilityData>(),
                        name = style.specKeyName,
                        groups = new List<CharPlannerGroupData>(),
                        isBaseLine = false
                    };
                    classData.specs.Add(existingSpec);
                }

                existingSpec.styleIds.Add(style.id);
            }

            foreach (CharPlannerStyleData style in classStyles)
            {
                CharPlannerSpecData existingSpec = classData.specs.FirstOrDefault(spec =>
                    string.Equals(spec.keyName, style.specKeyName, StringComparison.Ordinal));
                string groupName = GetStyleGroupName(style, classStyles);

                if (style.attackResultRequirement > 0)
                {
                    groupName = style.attackResultRequirement switch
                    {
                        1 => "After Miss",
                        2 => "After Hit",
                        3 => "After Parry",
                        4 => "After Block",
                        5 => "After Evade",
                        6 => "After Fumble",
                        7 => "After Style",
                        _ => "Unsupported " + style.attackResultRequirement
                    };

                    if (style.attackResultRequirement == 7)
                        style.openingStyle = FindStyle(classStyles, style.openingRequirementValue)?.name
                            ?? style.openingRequirementValue + " Not Found";
                }
                else
                {
                    groupName = style.openingRequirementType switch
                    {
                        0 => "Anytime",
                        1 => "Defensive",
                        2 => GetPositionalGroupName(style.openingRequirementValue),
                        _ => groupName
                    };
                }

                if (style.attackResultRequirement == 7 && style.openingRequirementType != 1)
                {
                    CharPlannerStyleData openingStyle = FindStyle(classStyles, style.openingRequirementValue);
                    style.openingStyle = openingStyle?.name ?? style.openingRequirementValue + " Not Found";
                    if (openingStyle != null)
                        groupName = GetStyleGroupName(openingStyle, classStyles);
                }

                CharPlannerGroupData group = existingSpec.groups.FirstOrDefault(existing =>
                    string.Equals(existing.key, groupName, StringComparison.Ordinal));
                if (group == null)
                {
                    group = new CharPlannerGroupData
                    {
                        key = groupName,
                        spells = new List<CharPlannerSpellData>(),
                        styles = new List<CharPlannerStyleData>(),
                        abilities = new List<CharPlannerAbilityData>()
                    };
                    existingSpec.groups.Add(group);
                }

                group.styles.Add(style);
                existingSpec.groups.Sort((left, right) => LocaleCompare(left.key, right.key));
            }
        }

        private CharPlannerStyleData ToStyleData(DbStyle style)
        {
            DbStyleXSpell styleSpell = _allStyleSpells.FirstOrDefault(candidate =>
                candidate.ClassID == style.ClassId && candidate.StyleID == style.ID);
            styleSpell ??= _allStyleSpells.FirstOrDefault(candidate => candidate.ClassID == 0 && candidate.StyleID == style.ID);

            DbSpell spell = styleSpell == null
                ? null
                : _allSpells.FirstOrDefault(candidate => candidate.SpellID == styleSpell.SpellID);

            return new CharPlannerStyleData
            {
                id = style.ID,
                name = style.Name,
                iconId = style.Icon,
                growthRate = style.GrowthRate,
                classId = style.ClassId,
                level = style.SpecLevelRequirement,
                attackResultRequirement = style.AttackResultRequirement,
                openingRequirementValue = style.OpeningRequirementValue,
                openingRequirementType = style.OpeningRequirementType,
                specKeyName = style.SpecKeyName,
                enduranceCost = style.EnduranceCost,
                bonusToHit = style.BonusToHit,
                bonusToDefense = style.BonusToDefense,
                objectType = "Style",
                description = spell?.Description,
                icon = Icons.ResolveStyle(style.Icon)
            };
        }

        private void AddBaseAbilities(CharPlannerClassData classData)
        {
            List<DbSpecXAbility> classAbilities = _allSpecAbilities
                .Where(ability => (ability.Spec?.Contains(classData.name, StringComparison.Ordinal) ?? false)
                    || ability.ClassId == classData.classId)
                .ToList();

            int baseClassId = GetBaseClassId(classData.classId);
            List<DbClassXSpecialization> baseSpecializations = _allClassSpecializations
                .Where(specialization => specialization.ClassID == classData.classId || specialization.ClassID == baseClassId)
                .ToList();

            foreach (DbClassXSpecialization specialization in baseSpecializations)
            {
                if (specialization.LevelAcquired != -100 && specialization.LevelAcquired != -1000)
                    continue;

                classAbilities.AddRange(_allSpecAbilities.Where(ability =>
                    string.Equals(ability.Spec, specialization.SpecKeyName, StringComparison.Ordinal)));
            }

            bool hasStyles = classData.specs.Any(spec => spec.styleIds.Count > 0)
                && classData.classId != (int)eCharacterClass.Friar;

            classAbilities = classAbilities
                .Where(ability => !ability.AbilityKey.Contains("Remove", StringComparison.Ordinal)
                    && !ability.AbilityKey.Contains("Staves", StringComparison.Ordinal)
                    && (!hasStyles || (!(ability.AbilityKey.Contains("Weaponry", StringComparison.Ordinal)
                        && !ability.AbilityKey.Contains("Shortbow", StringComparison.Ordinal)
                        && !ability.AbilityKey.Contains("Thrown", StringComparison.Ordinal))
                        || ability.SpecLevel > 5)))
                .GroupBy(ability => new { ability.AbilityKey, ability.AbilityLevel })
                .Select(group => group.First())
                .OrderBy(ability => ability.AbilityKey, StringComparer.CurrentCulture)
                .ToList();

            if (classAbilities.Count == 0)
                return;

            string keyName = classData.classId == (int)eCharacterClass.Nightshade
                ? classData.name
                : classData.name + "Base";
            CharPlannerSpecData existingLine = classData.specs.FirstOrDefault(spec =>
                string.Equals(spec.keyName, classData.name, StringComparison.Ordinal));
            bool makeNewLine = classData.classId == (int)eCharacterClass.Nightshade;

            if (existingLine != null && !makeNewLine)
                return;

            CharPlannerSpecData baseLine = new()
            {
                keyName = keyName,
                name = classData.name,
                spellIds = new List<int>(),
                styleIds = new List<int>(),
                abilities = new List<CharPlannerAbilityData>(),
                isBaseLine = true,
                groups = new List<CharPlannerGroupData>()
            };

            foreach (DbSpecXAbility ability in classAbilities)
            {
                if (classData.specs.Any(spec => string.Equals(spec.keyName, ability.Spec, StringComparison.Ordinal)))
                    continue;

                DbAbility definition = FindAbility(ability.AbilityKey);
                string description = definition?.Description ?? "No description";
                string name = definition == null
                    ? ability.AbilityKey
                    : ReplaceAbilityLevel(definition.Name, ability.AbilityLevel);
                if (string.IsNullOrEmpty(description))
                    description = "No description";
                if (string.IsNullOrEmpty(name))
                    name = ability.AbilityKey;

                if (ability.AbilityLevel > 0 && name.Contains("|", StringComparison.Ordinal) && name.Contains(";", StringComparison.Ordinal))
                {
                    string levelPrefix = ability.AbilityLevel + "|";
                    string selectedLevel = name
                        .Split(';', StringSplitOptions.RemoveEmptyEntries)
                        .FirstOrDefault(value => value.TrimStart().StartsWith(levelPrefix, StringComparison.Ordinal));
                    if (selectedLevel != null)
                    {
                        string[] parts = selectedLevel.Split('|');
                        if (parts.Length > 1)
                            name = parts[1].Trim();
                    }
                }

                baseLine.abilities.Add(new CharPlannerAbilityData
                {
                    key = ability.AbilityKey.Contains("Armor", StringComparison.Ordinal) ? "Armor" : ability.AbilityKey,
                    name = name,
                    level = ability.AbilityLevel,
                    specLevel = ability.SpecLevel,
                    description = description
                });
            }

            classData.specs.Add(baseLine);

            List<string> abilityKeys = new();
            foreach (CharPlannerAbilityData ability in baseLine.abilities)
            {
                if (!abilityKeys.Contains(ability.key))
                    abilityKeys.Add(ability.key);
            }

            foreach (string key in abilityKeys)
            {
                List<CharPlannerAbilityData> abilities = baseLine.abilities
                    .Where(ability => string.Equals(ability.key, key, StringComparison.Ordinal))
                    .OrderBy(ability => ability.specLevel)
                    .ToList();

                baseLine.groups.Add(new CharPlannerGroupData
                {
                    key = key,
                    spells = new List<CharPlannerSpellData>(),
                    styles = new List<CharPlannerStyleData>(),
                    abilities = abilities
                });
            }
        }

        private void AddRealmAbilities(CharPlannerClassData classData)
        {
            List<DbClassXRealmAbility> classRealmAbilities = _allClassRealmAbilities
                .Where(relation => relation.CharClass == classData.classId)
                .ToList();
            List<DbAbility> abilities = _allAbilities;

            foreach (DbClassXRealmAbility relation in classRealmAbilities)
            {
                DbAbility ability = abilities.FirstOrDefault(candidate =>
                    string.Equals(candidate.KeyName, relation.AbilityKey, StringComparison.Ordinal));
                if (ability == null)
                    continue;

                RealmAbility instance = SkillBase.GetNewAbilityInstance(ability.KeyName, 1) as RealmAbility;
                if (instance == null)
                    continue;

                List<int> costs = new();
                List<int> values = new();
                for (int level = 1; level <= instance.MaxLevel; level++)
                {
                    costs.Add(instance.CostForUpgrade(level - 1));
                    if (instance is RAStatEnhancer statEnhancer)
                        values.Add(statEnhancer.GetAmountForLevel(level));
                    if (instance is RAPropertyEnhancer propertyEnhancer)
                        values.Add(propertyEnhancer.GetAmountForLevel(level));
                }

                classData.realmAbilities.Add(new CharPlannerRealmAbilityData
                {
                    name = ability.Name,
                    classId = relation.CharClass,
                    delve = string.Join("\n", instance.DelveInfo),
                    costs = costs,
                    values = values,
                    isActive = instance is TimedRealmAbility
                });
            }

            classData.realmAbilities.Sort((left, right) => LocaleCompare(left.name, right.name));
        }

        private List<CharPlannerSpecGroupData> BuildSpecGroups(List<CharPlannerSpecData> specs)
        {
            List<CharPlannerSpecGroupData> result = new();
            foreach (CharPlannerSpecData spec in specs)
            {
                CharPlannerSpecGroupData group = result.FirstOrDefault(existing =>
                    string.Equals(existing.name, spec.groupName, StringComparison.Ordinal));
                if (group == null)
                {
                    group = new CharPlannerSpecGroupData
                    {
                        name = spec.groupName,
                        specs = new List<CharPlannerSpecData>()
                    };
                    result.Add(group);
                }

                group.specs.Add(spec);
            }

            return result;
        }

        private void SortSpecs(CharPlannerClassData classData)
        {
            classData.specs.Sort((left, right) =>
            {
                string leftName = (left.name ?? string.Empty).ToLowerInvariant();
                string rightName = (right.name ?? string.Empty).ToLowerInvariant();

                if (leftName == "mundane poisons") return 1;
                if (rightName == "mundane poisons") return -1;
                if (leftName == "thrown weapons") return 1;
                if (rightName == "thrown weapons") return -1;
                if (leftName == "stealth") return 1;
                if (rightName == "stealth") return -1;
                if (leftName == "parry") return 1;
                if (rightName == "parry") return -1;
                if (leftName == "shields") return 1;
                if (rightName == "shields") return -1;

                if (leftName == "celtic dual" || leftName == "dual wield" || leftName == "left axe") return 1;
                if (rightName == "celtic dual" || rightName == "dual wield" || rightName == "left axe") return -1;
                if (leftName.Contains("bow", StringComparison.Ordinal)) return 1;
                if (rightName.Contains("bow", StringComparison.Ordinal)) return -1;
                if (leftName == "celtic spear" || leftName == "large weapons" || leftName == "polearm"
                    || leftName == "twohanded" || leftName == "hand to hand" || leftName == "spear") return 1;
                if (rightName == "celtic spear" || rightName == "large weapons" || rightName == "polearm"
                    || rightName == "twohanded" || rightName == "hand to hand" || rightName == "spear") return -1;
                if (leftName == "critical strike") return 1;
                if (rightName == "critical strike") return -1;

                bool leftBaseLine = IsTrue(left.isBaseLine);
                bool rightBaseLine = IsTrue(right.isBaseLine);
                if (leftBaseLine && !rightBaseLine) return -1;
                if (rightBaseLine && !leftBaseLine) return 1;
                if (left.spellIds.Count == 0 && right.spellIds.Count > 0) return -1;
                if (right.spellIds.Count == 0 && left.spellIds.Count > 0) return 1;

                return LocaleCompare(left.name, right.name);
            });
        }

        private CharPlannerStyleData GetStyleGroupStyle(CharPlannerStyleData style, List<CharPlannerStyleData> classStyles)
        {
            return FindStyle(classStyles, style.openingRequirementValue);
        }

        private string GetStyleGroupName(CharPlannerStyleData style, List<CharPlannerStyleData> classStyles)
        {
            string groupName = "Other";

            if (style.attackResultRequirement == 7)
            {
                CharPlannerStyleData openingStyle = GetStyleGroupStyle(style, classStyles);
                style.openingStyle = openingStyle?.name ?? style.openingRequirementValue + " Not Found";
                if (openingStyle != null)
                    return GetStyleGroupName(openingStyle, classStyles);
            }

            switch (style.openingRequirementType)
            {
                case 0:
                    groupName = "Anytime";
                    groupName = style.attackResultRequirement switch
                    {
                        0 => "Anytime",
                        1 => "You Miss",
                        2 => "You Hit",
                        3 => "Target Parrys",
                        4 => "Target Blocks",
                        5 => "Target Evades",
                        6 => "You Fumble",
                        _ => "Unsupported " + style.attackResultRequirement
                    };
                    break;
                case 1:
                    groupName = style.attackResultRequirement switch
                    {
                        1 => "After Miss",
                        2 => "After Hit",
                        3 => "After Parry",
                        4 => "After Block",
                        5 => "After Evade",
                        6 => "After Fumble",
                        7 => "After Target Styles",
                        _ => "Unsupported " + style.attackResultRequirement
                    };
                    if (style.attackResultRequirement == 7)
                        style.openingStyle = FindStyle(classStyles, style.openingRequirementValue)?.name
                            ?? style.openingRequirementValue + " Not Found";
                    break;
                case 2:
                    groupName = GetPositionalGroupName(style.openingRequirementValue);
                    break;
            }

            return groupName;
        }

        private static string GetPositionalGroupName(int value)
        {
            string direction = value switch
            {
                0 => "Back",
                1 => "Side",
                2 => "Front",
                _ => string.Empty
            };
            return "Positional: " + direction;
        }

        private static CharPlannerStyleData FindStyle(List<CharPlannerStyleData> styles, int id)
        {
            return styles.FirstOrDefault(style => style.id == id);
        }

        private DbAbility FindAbility(string keyName)
        {
            return _allAbilities.FirstOrDefault(ability =>
                string.Equals(ability.KeyName, keyName, StringComparison.Ordinal));
        }

        private string GetSpellTypeName(DbSpell spell, int classId, int depth)
        {
            if (spell == null)
                return "No spell";

            if (spell.SubSpellID != 0 && depth < 10 && classId != (int)eCharacterClass.Animist)
            {
                DbSpell subSpell = _allSpells.FirstOrDefault(candidate => candidate.SpellID == spell.SubSpellID);
                if (subSpell != null)
                    return GetSpellTypeName(subSpell, classId, depth + 1);
            }

            if (string.Equals(spell.Type, "SummonMinion", StringComparison.Ordinal))
                return "Summon Minion";

            if (string.Equals(spell.Type, "CombatSpeedBuff", StringComparison.Ordinal))
                return string.Equals(spell.Target, "Group", StringComparison.Ordinal) ? "Celerity" : "Haste";

            if (string.IsNullOrEmpty(spell.Type))
                return "No " + spell.SpellID;

            string name = SplitCamelCase(spell.Type);
            if (spell.Type == "SpeedDecrease" && spell.Value >= 99)
                name = "Root";

            if (spell.CastTime == 0)
                name += " (inst)";
            if (string.Equals(spell.Target, "Pet", StringComparison.Ordinal))
                name += " (pet)";
            if (string.Equals(spell.Target, "Group", StringComparison.Ordinal))
                name = "Group " + name;

            if (spell.Range > 0 && spell.Radius > 0)
                name += " (aoe)";
            else if (spell.Radius > 0)
                name += " (pbaoe)";

            if (classId == (int)eCharacterClass.Animist && string.Equals(spell.Type, "Bomber", StringComparison.Ordinal))
            {
                DbSpell subSpell = _allSpells.FirstOrDefault(candidate => candidate.SpellID == spell.SubSpellID);
                if (subSpell != null)
                {
                    string childTypeName = GetSpellTypeName(subSpell, classId, 0)
                        .Replace(" (inst)", String.Empty, StringComparison.Ordinal)
                        .Replace(" (pet)", String.Empty, StringComparison.Ordinal);
                    name = childTypeName + " " + name;
                }
            }

            return name;
        }

        private static string SplitCamelCase(string value)
        {
            if (string.IsNullOrEmpty(value))
                return value;

            List<char> result = new();
            for (int i = 0; i < value.Length; i++)
            {
                char current = value[i];
                if (i > 0 && char.IsLower(value[i - 1]) && char.IsUpper(current))
                    result.Add(' ');
                result.Add(current);
            }

            return new string(result.ToArray());
        }

        private static string ReplaceAbilityLevel(string name, int level)
        {
            if (name == null)
                return null;

            int placeholderIndex = name.IndexOf("%n", StringComparison.Ordinal);
            if (placeholderIndex < 0)
                return name;

            string levelText = level.ToString();
            return name.Substring(0, placeholderIndex)
                + levelText
                + name.Substring(placeholderIndex + 2);
        }

        private static void StableSortSpellsByLevel(List<CharPlannerSpellData> spells)
        {
            for (int i = 1; i < spells.Count; i++)
            {
                CharPlannerSpellData value = spells[i];
                int j = i - 1;
                while (j >= 0 && value.level.HasValue && spells[j].level.HasValue
                    && value.level.Value < spells[j].level.Value)
                {
                    spells[j + 1] = spells[j];
                    j--;
                }

                spells[j + 1] = value;
            }
        }

        private static bool IsTrue(object value)
        {
            return value is bool boolean ? boolean : value is int number && number != 0;
        }

        private static int LocaleCompare(string left, string right)
        {
            return string.Compare(left ?? string.Empty, right ?? string.Empty, StringComparison.CurrentCulture);
        }

        private static string GetClassRealm(int classId)
        {
            return classId switch
            {
                16 or 17 or 20 or 15 or 14 or 18 => "Albion",
                57 or 52 or 51 or 53 or 54 => "Hibernia",
                38 or 36 or 37 or 35 => "Midgard",
                _ when classId <= 19 => "Albion",
                _ when classId <= 32 => "Midgard",
                _ => "Hibernia"
            };
        }

        private static int GetBaseClassId(int classId)
        {
            return classId switch
            {
                2 or 11 or 1 or 19 => 14,
                6 or 10 => 16,
                9 or 4 or 3 => 17,
                12 => 20,
                5 or 7 => 15,
                8 or 13 => 18,
                21 or 31 or 32 or 24 or 22 => 35,
                23 or 25 => 38,
                29 or 27 or 30 or 26 or 28 => 36,
                55 or 56 => 57,
                44 or 43 or 45 => 52,
                42 or 41 or 40 => 51,
                47 or 46 or 48 => 53,
                49 or 50 => 54,
                _ => 0
            };
        }

        private sealed class SpellGroup
        {
            public SpellGroup(string key)
            {
                Key = key;
            }

            public string Key { get; }
            public List<DbSpell> Spells { get; } = new();
        }

        private sealed class IconResolver
        {
            private readonly Dictionary<int, IconRow> _icons;
            private readonly Dictionary<int, int> _spellRows;
            private readonly Dictionary<int, int> _styleRows;

            private IconResolver(Dictionary<int, IconRow> icons, Dictionary<int, int> spellRows, Dictionary<int, int> styleRows)
            {
                _icons = icons;
                _spellRows = spellRows;
                _styleRows = styleRows;
            }

            public static IconResolver Load()
            {
                string[] paths =
                {
                    Path.Combine(AppContext.BaseDirectory, "icon_tables.json"),
                    Path.Combine(Directory.GetCurrentDirectory(), "icon_tables.json"),
                    Path.Combine(Directory.GetCurrentDirectory(), "apps", "launcher", "src", "data", "icon_tables.json")
                };

                foreach (string path in paths)
                {
                    if (!File.Exists(path))
                        continue;

                    try
                    {
                        IconTablesFile file = JsonSerializer.Deserialize<IconTablesFile>(
                            File.ReadAllText(path),
                            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                        if (file == null)
                            continue;

                        Dictionary<int, IconRow> icons = new();
                        foreach (int[] row in file.icons ?? new List<int[]>())
                        {
                            if (row.Length >= 4)
                                icons[row[0]] = new IconRow(row[1], row[2]);
                        }

                        return new IconResolver(
                            icons,
                            ToLookup(file.spell),
                            ToLookup(file.style));
                    }
                    catch (Exception exception)
                    {
                        Log.Warn($"Could not read character planner icon data from '{path}'.", exception);
                    }
                }

                Log.Warn("Character planner icon data was not found; icon payloads will be omitted.");
                return new IconResolver(new Dictionary<int, IconRow>(), new Dictionary<int, int>(), new Dictionary<int, int>());
            }

            public CharPlannerSpellIconData ResolveSpell(int id)
            {
                return Resolve(id, _spellRows, row => new CharPlannerSpellIconData
                {
                    spellId = id,
                    borderId = row.BorderId,
                    iconLocation = row.BaseIconId
                });
            }

            public CharPlannerStyleIconData ResolveStyle(int id)
            {
                return Resolve(id, _styleRows, row => new CharPlannerStyleIconData
                {
                    styleId = id,
                    borderId = row.BorderId,
                    iconLocation = row.BaseIconId
                });
            }

            private T Resolve<T>(int id, Dictionary<int, int> lookup, Func<IconRow, T> create)
                where T : class
            {
                if (id <= 0 || !lookup.TryGetValue(id, out int row) || !_icons.TryGetValue(row, out IconRow icon))
                    return null;

                return create(icon);
            }

            private static Dictionary<int, int> ToLookup(List<int[]> rows)
            {
                Dictionary<int, int> result = new();
                foreach (int[] row in rows ?? new List<int[]>())
                {
                    if (row.Length >= 2)
                        result[row[0]] = row[1];
                }

                return result;
            }

            private sealed record IconRow(int BaseIconId, int BorderId);

            private sealed class IconTablesFile
            {
                public List<int[]> icons { get; set; }
                public List<int[]> spell { get; set; }
                public List<int[]> style { get; set; }
            }
        }
    }

    internal sealed class CharPlannerClassData
    {
        public string name { get; set; }
        public string realm { get; set; }
        public List<string> playableRaces { get; set; }
        public int classId { get; set; }
        public List<CharPlannerSpecData> specs { get; set; }
        public int specMultiplier { get; set; }
        public List<CharPlannerRealmAbilityData> realmAbilities { get; set; }
        public bool isBaseClass { get; set; }
        public List<CharPlannerSpecGroupData> specGroups { get; set; }
    }

    internal sealed class CharPlannerSpecData
    {
        public string keyName { get; set; }
        public string name { get; set; }
        public List<int> spellIds { get; set; }
        public List<int> styleIds { get; set; }
        public List<CharPlannerAbilityData> abilities { get; set; }
        public List<CharPlannerGroupData> groups { get; set; }
        public object isBaseLine { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string groupName { get; set; }
    }

    internal sealed class CharPlannerGroupData
    {
        public string key { get; set; }
        public List<CharPlannerSpellData> spells { get; set; }
        public List<CharPlannerStyleData> styles { get; set; }
        public List<CharPlannerAbilityData> abilities { get; set; }
    }

    internal sealed class CharPlannerAbilityData
    {
        public string key { get; set; }
        public string name { get; set; }
        public int level { get; set; }
        public int specLevel { get; set; }
        public string description { get; set; }
    }

    internal sealed class CharPlannerSpellData
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public CharPlannerPetSpellData petSpell { get; set; }
        public string name { get; set; }
        public double value { get; set; }
        public int spellId { get; set; }
        public int iconId { get; set; }
        public string description { get; set; }
        public int subSpellID { get; set; }
        public string target { get; set; }
        public int range { get; set; }
        public int recastDelay { get; set; }
        public int duration { get; set; }
        public double castTime { get; set; }
        public double damage { get; set; }
        public int damageType { get; set; }
        public int frequency { get; set; }
        public string type { get; set; }
        public int power { get; set; }
        public int effectGroup { get; set; }
        public int radius { get; set; }
        public string objectType { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? level { get; set; }
        public string friendlyName { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public CharPlannerSpellIconData icon { get; set; }
    }

    internal sealed class CharPlannerPetSpellData
    {
        public string name { get; set; }
        public string type { get; set; }
        public int duration { get; set; }
        public double damage { get; set; }
        public int damageType { get; set; }
        public double value { get; set; }
        public int range { get; set; }
        public double castTime { get; set; }
    }

    internal sealed class CharPlannerStyleData
    {
        public int id { get; set; }
        public string name { get; set; }
        public int iconId { get; set; }
        public double growthRate { get; set; }
        public int classId { get; set; }
        public int level { get; set; }
        public int attackResultRequirement { get; set; }
        public int openingRequirementValue { get; set; }
        public int openingRequirementType { get; set; }
        public string specKeyName { get; set; }
        public int enduranceCost { get; set; }
        public int bonusToHit { get; set; }
        public int bonusToDefense { get; set; }
        public string objectType { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string description { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string openingStyle { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public CharPlannerStyleIconData icon { get; set; }
    }

    internal sealed class CharPlannerSpellIconData
    {
        public int spellId { get; set; }
        public int borderId { get; set; }
        public int iconLocation { get; set; }
    }

    internal sealed class CharPlannerStyleIconData
    {
        public int styleId { get; set; }
        public int borderId { get; set; }
        public int iconLocation { get; set; }
    }

    internal sealed class CharPlannerRealmAbilityData
    {
        public string name { get; set; }
        public int classId { get; set; }
        public string delve { get; set; }
        public List<int> costs { get; set; }
        public List<int> values { get; set; }
        public bool isActive { get; set; }
    }

    internal sealed class CharPlannerSpecGroupData
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string name { get; set; }
        public List<CharPlannerSpecData> specs { get; set; }
    }
}
