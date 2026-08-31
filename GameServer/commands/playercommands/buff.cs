using System;
using System.Collections.Generic;
using System.Linq;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.Spells;
using DOL.Language;

namespace DOL.GS.Commands
{
    [CmdAttribute("&buff", ePrivLevel.Player, "Buff Command, automatically buff up targets",
        "/buff <self|target|class> <buffs|all> Buffs the specified target with the specified buffs (see below)",
        "/buff pet Buffs your pet with highest available pet buffs",
        "Example: /buff target dex,con,saf",
        "Example: /buff shaman dex,con (buffs every shaman in your group)",
        "Prefix a buff with 'low' to use the 2nd highest tier (e.g. lowdq, lowsc, lowstr)",
        "Use 'all' to cast everything you can.",
        "Available shortcuts: str, con, dex, sc, dq, acu, af, saf, paf, abs, cel, has, haste, da, ds, dam, hreg, reg, hot, preg, pom, pot, ereg, end, fat, mez, bt, dproc, oproc, hcm, cold, matt, heat, bse, body, spir, ener, piercing")]
    public class BuffCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private const int RANGE = 1500;

        private static IReadOnlyDictionary<string, eSpellType> _buffLookupTable;
        private static string[] _allBuffKeys;

        static BuffCommandHandler()
        {
            _buffLookupTable = new Dictionary<string, eSpellType>(StringComparer.OrdinalIgnoreCase)
            {
                {"str",      eSpellType.StrengthBuff},
                {"con",      eSpellType.ConstitutionBuff},
                {"dex",      eSpellType.DexterityBuff},
                {"sc",       eSpellType.StrengthConstitutionBuff},
                {"dq",       eSpellType.DexterityQuicknessBuff},
                {"acu",      eSpellType.AcuityBuff},
                {"af",       eSpellType.BaseArmorFactorBuff},
                {"saf",      eSpellType.SpecArmorFactorBuff},
                {"paf",      eSpellType.PaladinArmorFactorBuff},
                {"abs",      eSpellType.ArmorAbsorptionBuff},
                {"cel",      eSpellType.CelerityBuff},
                {"has",      eSpellType.CombatSpeedBuff},
                {"haste",    eSpellType.CombatSpeedBuff},
                {"da",       eSpellType.DamageAdd},
                {"ds",       eSpellType.DamageShield},
                {"dam",      eSpellType.MeleeDamageBuff},
                {"hreg",     eSpellType.HealthRegenBuff},
                {"reg",      eSpellType.HealthRegenBuff},
                {"hot",      eSpellType.HealOverTime},
                {"preg",     eSpellType.PowerRegenBuff},
                {"pom",      eSpellType.PowerRegenBuff},
                {"pot",      eSpellType.PowerOverTime},
                {"ereg",     eSpellType.EnduranceRegenBuff},
                {"end",      eSpellType.EnduranceRegenBuff},
                {"fat",      eSpellType.FatigueConsumptionBuff},
                {"mez",      eSpellType.MesmerizeDurationBuff},
                {"bt",       eSpellType.Bladeturn},
                {"dproc",    eSpellType.DefensiveProc}, // Won't work well if the player has more than one.
                {"oproc",    eSpellType.OffensiveProc}, // Won't work well if the player has more than one.
                {"hcm",      eSpellType.HeatColdMatterBuff},
                {"cold",     eSpellType.ColdResistBuff},
                {"matt",     eSpellType.MatterResistBuff},
                {"heat",     eSpellType.HeatResistBuff},
                {"bse",      eSpellType.BodySpiritEnergyBuff},
                {"body",     eSpellType.BodyResistBuff},
                {"spir",     eSpellType.SpiritResistBuff},
                {"ener",     eSpellType.EnergyResistBuff},
                {"piercing", eSpellType.PiercingMagic}
            };

            _allBuffKeys = _buffLookupTable
                .GroupBy(kv => kv.Value)
                .Select(g => g.First().Key)
                .ToArray();

        }

        private static Spell ResolvePetBuffSpell(Spell spell) =>
            spell.SpellType == eSpellType.PetSpell && spell.SubSpellID > 0
                ? SkillBase.GetSpellByID(spell.SubSpellID) ?? spell
                : spell;

        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "buff"))
                return;

            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            if (args[1].Equals("help", StringComparison.OrdinalIgnoreCase))
            {
                client.Out.SendCustomTextWindow("Buff Command Help", new[]
                {
                    "Automatically cast the best available buffs on yourself, your target, group members of a given class, or your pet.",
                    "",
                    "Buff yourself:",
                    "/buff self <buffs|all>",
                    "",
                    "Buff your current target:",
                    "/buff target <buffs|all>",
                    "",
                    "Buff all group members of that class:",
                    "/buff <class> <buffs|all>",
                    "",
                    "Buff your pet with pet buffs:",
                    "/buff pet",
                    "",
                    "Prefix a buff with 'low' to use the 2nd highest tier (e.g. lowdq, lowsc, lowstr)",
                    "Use 'all' to cast everything you can.",
                    "",
                    "",
                    "Available shortcuts:",
                    "str          = Strength Buff",
                    "con          = Constitution Buff",
                    "dex          = Dexterity Buff",
                    "sc           = Strength/Constitution Buff",
                    "dq           = Dexterity/Quickness Buff",
                    "acu          = Acuity Buff",
                    "af           = Base Armor Factor Buff",
                    "saf          = Spec Armor Factor Buff",
                    "paf          = Paladin Armor Factor Buff",
                    "abs          = Armor Absorption Buff",
                    "cel          = Celerity Buff",
                    "has, haste   = Haste (Combat Speed Buff)",
                    "da           = Damage Add",
                    "ds           = Damage Shield",
                    "dam          = Melee Damage Buff",
                    "hreg, reg    = Health Regen Buff",
                    "hot          = Heal Over Time",
                    "preg, pom    = Power Regen Buff",
                    "pot          = Power Over Time",
                    "ereg, end    = Endurance Regen Buff",
                    "fat          = Fatigue Consumption Buff",
                    "mez          = Mez Duration Buff",
                    "bt           = Bladeturn",
                    "dproc        = Defensive Proc",
                    "oproc        = Offensive Proc",
                    "hcm          = Heat/Cold/Matter Resist Buff",
                    "cold         = Cold Resist Buff",
                    "matt         = Matter Resist Buff",
                    "heat         = Heat Resist Buff",
                    "bse          = Body/Spirit/Energy Resist Buff",
                    "body         = Body Resist Buff",
                    "spir         = Spirit Resist Buff",
                    "ener         = Energy Resist Buff",
                    "piercing     = Piercing Magic",
                });
                return;
            }

            string targetArg = args[1];

            // /buff pet needs no buff-key argument; all other modes require one.
            bool isPetTarget = targetArg.Equals("pet", StringComparison.OrdinalIgnoreCase);

            if (args.Length < 3 && !isPetTarget)
            {
                DisplaySyntax(client);
                return;
            }

            if (!IsInAllowedArea())
            {
                ChatUtil.SendSystemMessage(client.Player, LanguageMgr.GetTranslation(client.Account.Language, "PLCommands.Buff.Err.NotAllowed"));
                return;
            }

            bool isClassTarget = !targetArg.Equals("target", StringComparison.OrdinalIgnoreCase) &&
                                 !targetArg.Equals("self", StringComparison.OrdinalIgnoreCase) &&
                                 !isPetTarget;

            // Resolve targets.
            // All three modes (target, self, class) lock targets at command time.
            // The player's target UI is never modified by this command.
            List<GameLiving> targets = new();
            GameLiving primaryTarget; // Used only for spell eligibility checks (sameGroup, isControlledPet, SELF filter).

            if (isClassTarget)
            {
                // Class targeting only works in a group
                if (client.Player.Group == null)
                {
                    ChatUtil.SendSystemMessage(client.Player, LanguageMgr.GetTranslation(client.Account.Language, "PLCommands.Buff.Err.NotInGroup"));
                    return;
                }

                if (!Enum.TryParse<eCharacterClass>(targetArg, true, out var classEnum))
                {
                    ChatUtil.SendResistMessage(client.Player, LanguageMgr.GetTranslation(client.Account.Language, "PLCommands.Buff.Err.ClassNotFound", targetArg));
                    return;
                }

                foreach (GamePlayer member in client.Player.Group.GetPlayersInTheGroup())
                {
                    if (member.CharacterClass.ID == (int)classEnum)
                        targets.Add(member);
                }

                if (targets.Count == 0)
                {
                    ChatUtil.SendResistMessage(client.Player, LanguageMgr.GetTranslation(client.Account.Language, "PLCommands.Buff.Err.ClassNotFound", targetArg));
                    return;
                }

                // Validate all targets are within range and in LOS, filter out invalid ones
                List<GameLiving> validTargets = new();
                List<string> outOfRangeNames = new();
                foreach (GameLiving target in targets)
                {
                    if (!client.Player.IsWithinRadius(target, RANGE))
                    {
                        outOfRangeNames.Add(target.GetName(0, true));
                        continue;
                    }
                    validTargets.Add(target);
                }
                if (validTargets.Count == 0)
                {
                    ChatUtil.SendResistMessage(client.Player, LanguageMgr.GetTranslation(client.Account.Language, "PLCommands.Buff.Err.TooFarAway", string.Join(", ", outOfRangeNames)));
                    return;
                }
                targets = validTargets;
                if (outOfRangeNames.Count > 0)
                    ChatUtil.SendResistMessage(client.Player, LanguageMgr.GetTranslation(client.Account.Language, "PLCommands.Buff.Warn.SomeOutOfRange", string.Join(", ", outOfRangeNames)));
                primaryTarget = client.Player;  // For class targeting, spell eligibility checks use the caster as the reference target
            }
            else if (targetArg.Equals("self", StringComparison.OrdinalIgnoreCase))
            {
                // Self: always lock to caster.
                targets.Add(client.Player);
                primaryTarget = client.Player;
            }
            else if (isPetTarget)
            {
                // Pet: always targets the player's own controlled pet (no target selection needed).
                GameNPC pet = client.Player.ControlledBrain?.Body;

                if (pet == null)
                {
                    ChatUtil.SendResistMessage(client.Player, LanguageMgr.GetTranslation(client.Account.Language, "PLCommands.Buff.Err.NoPet"));
                    return;
                }

                if (!client.Player.IsWithinRadius(pet, RANGE))
                {
                    ChatUtil.SendResistMessage(client.Player, LanguageMgr.GetTranslation(client.Account.Language, "PLCommands.Buff.Err.TooFarAway", pet.GetName(0, true)));
                    return;
                }

                targets.Add(pet);
                primaryTarget = pet;

                // Also buff sub-pets controlled by the main pet (e.g. bonedancer minions).
                IControlledBrain[] subPetList = pet.ControlledNpcList;
                if (subPetList != null)
                {
                    foreach (IControlledBrain subBrain in subPetList)
                    {
                        if (subBrain?.Body is GameNPC subPet && client.Player.IsWithinRadius(subPet, RANGE))
                            targets.Add(subPet);
                    }
                }
            }
            else
            {
                // 'target' keyword: lock the current target at command time.
                // Switching target during the cast has no effect — buffs always land on this target.
                GameLiving currentTarget = client.Player.TargetObject as GameLiving;

                if (currentTarget == null)
                {
                    ChatUtil.SendResistMessage(client.Player, LanguageMgr.GetTranslation(client.Account.Language, "PLCommands.Buff.Err.NoTarget"));
                    return;
                }

                if (!client.Player.TargetInView)
                {
                    ChatUtil.SendResistMessage(client.Player, LanguageMgr.GetTranslation(client.Account.Language, "PLCommands.Buff.Err.CantSeeTarget"));
                    return;
                }

                if (!client.Player.IsWithinRadius(currentTarget, RANGE))
                {
                    ChatUtil.SendResistMessage(client.Player, LanguageMgr.GetTranslation(client.Account.Language, "PLCommands.Buff.Err.TooFarAway", currentTarget.GetName(0, true)));
                    return;
                }

                // Lock the target at command time — buffs always land on this target.
                targets.Add(currentTarget);
                primaryTarget = currentTarget;
            }

            // Class-targeted spells are always in-group; for single targets compute normally.
            // Pets have no group, so GROUP spells are intentionally not allowed on them.
            bool sameGroup = isClassTarget || (client.Player.Group == null ? client.Player == primaryTarget : client.Player.Group == primaryTarget.Group);

            List<(Spell, SpellLine)> buffsToCast = new();
            List<(Skill, Skill)> useableSkills = client.Player.GetAllUsableSkills();
            List<(SpellLine, List<Skill>)> useableLists = client.Player.GetAllUsableListSpells();

            if (isPetTarget)
            {
                // Auto-collect all usable PET-targeted spells, excluding heals.
                // Keep the strongest (highest value, then damage) per spell type.
                Dictionary<eSpellType, (Spell spell, SpellLine spellLine)> bestPerType = new();

                foreach ((Skill skill, Skill line) in useableSkills)
                {
                    if (skill is Spell s && line is SpellLine sl && IsCandidatePetSpell(s))
                        TryAddBest(bestPerType, s, sl);
                }

                foreach ((SpellLine line, List<Skill> spells) in useableLists)
                {
                    foreach (Skill skill in spells)
                    {
                        if (skill is Spell s && IsCandidatePetSpell(s))
                            TryAddBest(bestPerType, s, line);
                    }
                }

                buffsToCast.AddRange(bestPerType.Values);

                static bool IsCandidatePetSpell(Spell spell) =>
                    spell.Target == eSpellTarget.PET &&
                    !spell.IsPulsing &&
                    spell.RecastDelay == 0 &&
                    (spell.IsConcentration || spell.Duration > 300000) &&
                    spell.SpellType is not (
                        eSpellType.Heal or eSpellType.HealOverTime or eSpellType.HealthRegenBuff or
                        eSpellType.CombatHeal or eSpellType.MercHeal or eSpellType.OmniHeal or
                        eSpellType.PBAoEHeal or eSpellType.PBAEHeal or eSpellType.SickHeal or
                        eSpellType.SpreadHeal or eSpellType.EnduranceHeal or eSpellType.PowerHeal or
                        eSpellType.SavageEnduranceHeal or eSpellType.EfficientHealing or eSpellType.HealFlask);

                static void TryAddBest(Dictionary<eSpellType, (Spell spell, SpellLine spellLine)> dict, Spell spell, SpellLine line)
                {
                    Spell effectiveSpell = ResolvePetBuffSpell(spell);

                    if (!dict.TryGetValue(effectiveSpell.SpellType, out var cur))
                    {
                        dict[effectiveSpell.SpellType] = (spell, line);
                        return;
                    }

                    Spell currentEffectiveSpell = ResolvePetBuffSpell(cur.spell);

                    if (effectiveSpell.Value > currentEffectiveSpell.Value ||
                        (effectiveSpell.Value == currentEffectiveSpell.Value && effectiveSpell.Damage > currentEffectiveSpell.Damage))
                        dict[effectiveSpell.SpellType] = (spell, line);
                }
            }
            else
            {
                // Buff keys are comma-separated; join all remaining args so spaces around commas are handled correctly.
                // e.g. "/buff target af, str , con" splits args into ["af,", "str", ",", "con"] — concat fixes that.
                string[] buffKeys = string.Concat(args.Skip(2)).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                bool isCastingEveryBuff = buffKeys.Length > 0 && buffKeys[0].Equals("all", StringComparison.OrdinalIgnoreCase);

                if (isCastingEveryBuff)
                    buffKeys = _allBuffKeys;

                List<(Spell spell, SpellLine spellLine)> validSpells = new();
                HashSet<eSpellType> addedTypes = new(buffKeys.Length);

                foreach (string rawBuffKey in buffKeys)
                {
                    // Support 'low' prefix to select the 2nd highest tier (e.g. lowdq, lowsc)
                    bool isLow = rawBuffKey.StartsWith("low", StringComparison.OrdinalIgnoreCase) && rawBuffKey.Length > 3;
                    string buffKey = isLow ? rawBuffKey[3..] : rawBuffKey;

                    if (!_buffLookupTable.TryGetValue(buffKey, out eSpellType buffType))
                    {
                        ChatUtil.SendSystemMessage(client.Player, LanguageMgr.GetTranslation(client.Account.Language, "PLCommands.Buff.Err.InvalidShortcut", rawBuffKey));
                        continue;
                    }

                    // Collect all valid spells for this buff type so we can select by rank
                    validSpells.Clear();

                    foreach ((Skill skill, Skill line) in useableSkills)
                    {
                        if (skill is Spell useableSpell && line is SpellLine useableLine && IsValidSpell(useableSpell, buffType))
                            validSpells.Add((useableSpell, useableLine));
                    }

                    foreach ((SpellLine line, List<Skill> spells) in useableLists)
                    {
                        foreach (Skill skill in spells)
                        {
                            if (skill is Spell useableSpell && IsValidSpell(useableSpell, buffType))
                                validSpells.Add((useableSpell, line));
                        }
                    }

                    if (validSpells.Count == 0)
                    {
                        if (!isCastingEveryBuff)
                            ChatUtil.SendSystemMessage(client.Player, LanguageMgr.GetTranslation(client.Account.Language, "PLCommands.Buff.Err.NoBuffAvailable", rawBuffKey));

                        continue;
                    }

                    // Sort descending by value then damage so index 0 = strongest, 1 = 2nd strongest
                    validSpells.Sort(static (a, b) =>
                    {
                        Spell resolvedA = ResolvePetBuffSpell(a.spell);
                        Spell resolvedB = ResolvePetBuffSpell(b.spell);
                        int cmp = resolvedB.Value.CompareTo(resolvedA.Value);
                        return cmp != 0 ? cmp : resolvedB.Damage.CompareTo(resolvedA.Damage);
                    });

                    int spellIndex = isLow && validSpells.Count > 1 ? 1 : 0;

                    if (addedTypes.Add(ResolvePetBuffSpell(validSpells[spellIndex].spell).SpellType))
                        buffsToCast.Add(validSpells[spellIndex]);
                }
            }

            if (buffsToCast.Count == 0)
                return;

            // Pre-check: fail fast if the player can't afford the total cost right now.
            // Each spell is counted once regardless of how many targets receive it.
            int expectedManaCost = 0;

            foreach ((Spell spell, SpellLine line) in buffsToCast)
            {
                if (spell is not null && ScriptMgr.CreateSpellHandler(client.Player, spell, line) is SpellHandler h)
                    expectedManaCost += h.PowerCost(targets[0]);
            }

            if (client.Player.Mana < expectedManaCost)
            {
                ChatUtil.SendSystemMessage(client.Player, LanguageMgr.GetTranslation(client.Account.Language, "PLCommands.Buff.Err.NotEnoughPower"));
                return;
            }

            BuffCommandSpell buffCommandSpell = CreateBuffCommandSpell(buffsToCast, targets);
            buffCommandSpell.CastTarget = isClassTarget ? client.Player : targets[0];
            SpellLine spellLine = SkillBase.GetSpellLine(GlobalSpellsLines.Reserved_Spells);

            client.Player.CastSpell(buffCommandSpell, spellLine);

            bool IsInAllowedArea()
            {
                if ((ePrivLevel) client.Account.PrivLevel > ePrivLevel.Player)
                    return true;

                // Old frontiers
                if (client.Player.CurrentZone.IsOF)
                {
                    if (CheckBorderKeep())
                        return true;

                    foreach (AbstractArea area in client.Player.CurrentRegion.GetAreasOfSpot(client.Player).OfType<AbstractArea>())
                    {
                        switch (area.Description)
                        {
                            case "Castle Sauvage":
                            case "Snowdonia Fortress":
                            case "Svasud Faste":
                            case "Vindsaul Faste":
                            case "Druim Ligen":
                            case "Druim Cain":
                            case "Hibernia's Hadrian's Wall Outpost":
                            case "Hibernia's Odin's Gate Outpost":
                            case "Albion's Odin's Gate Outpost":
                            case "Albion's Emain Macha Outpost":
                            case "Midgard's Emain Macha Outpost":
                            case "Midgard's Hadrian's Wall Outpost":
                                return true;
                        }
                    }

                    return false;
                }

                // Darkness Falls
                if (client.Player.CurrentRegion.ID == 249)
                {
                    foreach (AbstractArea area in client.Player.CurrentRegion.GetAreasOfSpot(client.Player).OfType<AbstractArea>())
                    {
                        switch (area.Description)
                        {
                            case "Darkness Falls Albion Entrance":
                            case "Darkness Falls Midgard Entrance":
                            case "Darkness Falls Hibernia Entrance":
                                return true;
                        }
                    }
                    return false;
                }

                // Thid
                if (client.Player.CurrentRegion.ID == 238)
                    return CheckBorderKeep();

                return true;
            }

            bool CheckBorderKeep()
            {
                // Portal Keep Check:
                // The radius should be large enough for players to be able to cast from outside.
                AbstractGameKeep keep = GameServer.KeepManager.GetClosestKeepToSpot(client.Player.CurrentRegionID, client.Player, 2500);
                return keep != null && keep.IsPortalKeep;
            }

            bool IsValidSpell(Spell spell, eSpellType buffType)
            {
                // Ignore pulsing spells, spells with a cooldown, non-concentration spells with a short duration (5 minutes).
                if (spell == null ||
                    ResolvePetBuffSpell(spell).SpellType != buffType ||
                    spell.IsPulsing ||
                    spell.RecastDelay > 0 ||
                    (!spell.IsConcentration && spell.Duration <= 300000))
                {
                    return false;
                }

                if (spell.SpellType == eSpellType.PetSpell && client.Player.ControlledBrain?.Body == null)
                    return false;

                switch (spell.Target)
                {
                    case eSpellTarget.SELF:
                    {
                        // Only allow SELF spells if the caster is the target
                        if (client.Player != primaryTarget)
                            return false;
                        break;
                    }
                    case eSpellTarget.GROUP:
                    {
                        if (!sameGroup)
                            return false;

                        break;
                    }
                    case eSpellTarget.PET:
                    {
                        // Only allow PET buffs on the player's own pet
                        if (!(primaryTarget is GameNPC pet && pet.Brain is ControlledMobBrain && client.Player.ControlledBrain?.Body == pet))
                            return false;
                        break;
                    }
                    case eSpellTarget.REALM:
                        break;
                    default:
                        return false;
                }

                return true;
            }

            BuffCommandSpell CreateBuffCommandSpell(List<(Spell, SpellLine)> spellsToCast, List<GameLiving> intendedTargets)
            {
                DbSpell dbSpell = new()
                {
                    Name = "Buff Command",
                    ClientEffect = 11325, // A random ID. Maybe use one that matches the player's realm if we want to be fancy?
                    DamageType = (int) eDamageType.Natural,
                    Target = eSpellTarget.REALM.ToString(),
                    Type = eSpellType.BuffCommand.ToString(),
                    CastTime = 3,
                    Range = 0  // Range is validated in OnCommand; 0 prevents CheckEndCast from requiring a TargetObject
                };

                return new BuffCommandSpell(dbSpell, 0, spellsToCast, intendedTargets);
            }
        }
    }

    public class BuffCommandSpell : Spell
    {
        public List<(Spell, SpellLine)> BuffsToCast { get; }
        public List<GameLiving> IntendedTargets { get; }
        public GameLiving CastTarget { get; set; }

        public BuffCommandSpell(DbSpell dbspell, int requiredLevel, List<(Spell, SpellLine)> buffsToCast, List<GameLiving> intendedTargets) : base(dbspell, requiredLevel)
        {
            BuffsToCast = buffsToCast;
            IntendedTargets = intendedTargets;
            CastTarget = null;
        }
    }

    [SpellHandlerAttribute(eSpellType.BuffCommand)]
    public class BuffCommandSpellHandler : SingleStatBuff
    {
        public BuffCommandSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }

        public override eProperty Property1 => eProperty.Undefined;
        
        public override bool CheckBeginCast(GameLiving selectedTarget)
        {
            return CheckBeginCast(selectedTarget, false);
        }
        
        public override bool CheckBeginCast(GameLiving selectedTarget, bool quiet)
        {
            if (Spell is BuffCommandSpell buffSpell)
            {
                // For pet buffs, skip target validation since we've already validated in OnCommand
                if (buffSpell.IntendedTargets.All(t => t is GameNPC npc && npc.Brain is ControlledMobBrain))
                    return true;
                
                // Use the stored CastTarget instead of relying on TargetObject to avoid desync issues
                if (buffSpell.CastTarget != null)
                    return base.CheckBeginCast(buffSpell.CastTarget, quiet);
            }
            return base.CheckBeginCast(selectedTarget, quiet);
        }

        public override void FinishSpellCast(GameLiving target)
        {
            if (Spell is BuffCommandSpell buffCommandSpell)
            {
                // Each spell is counted once regardless of how many targets receive it.
                int totalCost = 0;

                foreach ((Spell spell, SpellLine spellLine) in buffCommandSpell.BuffsToCast)
                {
                    if (spell is null)
                        continue;

                    if (ScriptMgr.CreateSpellHandler(Caster, spell, spellLine) is SpellHandler handler)
                        totalCost += handler.PowerCost(buffCommandSpell.IntendedTargets[0]);
                }

                if (Caster.Mana < totalCost)
                {
                    if (Caster is GamePlayer p)
                        ChatUtil.SendResistMessage(p, LanguageMgr.GetTranslation(p.Client.Account.Language, "PLCommands.Buff.Err.NotEnoughPower"));

                    return;
                }

                Caster.Mana -= totalCost;

                // Pass CastTarget so StartSpell/SelectTargets receives the correct target (e.g. pet when player has nothing selected).
                base.FinishSpellCast(buffCommandSpell.CastTarget ?? target);
                return;
            }

            base.FinishSpellCast(target);
        }

        public override void OnDirectEffect(GameLiving target)
        {
            if (Spell is not BuffCommandSpell buffCommandSpell)
                return;

            foreach (GameLiving resolvedTarget in buffCommandSpell.IntendedTargets)
            {
                foreach ((Spell spell, SpellLine spellLine) in buffCommandSpell.BuffsToCast)
                {
                    if (spell is null)
                        continue;

                    // SELF spells only apply to the caster, never to other group members
                    if (spell.Target == eSpellTarget.SELF && resolvedTarget != Caster)
                        continue;

                    // Apply bolster spell upgrade if the caster is bolstered (e.g. Thidranki).
                    // Follows the same pattern as CastingComponent to produce the upgraded version.
                    Spell spellToApply = spell;
                    if (Caster is GamePlayer casterPlayer &&
                        casterPlayer.Bolstered &&
                        casterPlayer.BolsterSpellMap != null &&
                        casterPlayer.BolsterSpellMap.TryGetValue(spell.ID, out Spell bolsteredSpell))
                    {
                        spellToApply = new Spell(bolsteredSpell, bolsteredSpell.SpellType);
                        spellToApply.Name = spell.Name;
                        spellToApply.ID = spell.ID;
                    }

                    GameLiving spellCaster = Caster;

                    if (spellToApply.SpellType == eSpellType.PetSpell && spellToApply.SubSpellID > 0)
                    {
                        Spell petSubSpell = SkillBase.GetSpellByID(spellToApply.SubSpellID);

                        if (petSubSpell?.Clone() is not Spell clonedPetSpell)
                            continue;

                        clonedPetSpell.Level = spellToApply.Level;
                        clonedPetSpell.CastTime = 0;
                        spellCaster = Caster.ControlledBrain?.Body ?? resolvedTarget;

                        if (ScriptMgr.CreateSpellHandler(spellCaster, clonedPetSpell, spellLine) is not SpellHandler petSpellHandler)
                            continue;

                        petSpellHandler.ApplyEffectOnTarget(resolvedTarget);
                        continue;
                    }

                    if (spellToApply.Clone() is not Spell clonedSpell)
                        continue;

                    clonedSpell.CastTime = 0;

                    if (ScriptMgr.CreateSpellHandler(spellCaster, clonedSpell, spellLine) is not SpellHandler spellHandler)
                        continue;

                    spellHandler.ApplyEffectOnTarget(resolvedTarget);
                }
            }
        }
    }
}
