using System;
using System.Collections.Generic;
using DOL.GS.Keeps;
using DOL.GS.RealmAbilities;
using DOL.GS.SkillHandler;

namespace DOL.GS.Bots
{
    public partial class BotPlayer
    {
        internal static string RealmAbilityKey(Ability ability)
        {
            // Live stat RAs can have different DB keys from the original-frontiers set.
            if (ability is RAStatEnhancer stat)
            {
                return stat.Property switch
                {
                    eProperty.Strength => "AugStr",
                    eProperty.Dexterity => "AugDex",
                    eProperty.Constitution => "AugCon",
                    eProperty.Quickness => "AugQui",
                    eProperty.Acuity => "AugAcu",
                    _ => ability.KeyName
                };
            }
            if (ability is XIgnorePainAbility) return "IgnorePain";
            if (ability is MasteryofConcentrationAbility or AtlasOF_MasteryofConcentration) return "MasteryOfConcentration";
            if (ability is PurgeAbility && ability is not AtlasOF_GroupPurge) return "Purge";
            string key = ability.KeyName;
            return key.StartsWith("AtlasOF_", StringComparison.Ordinal) ? key.Substring(8) : key;
        }

        internal bool TrainRealmAbilities()
        {
            if (RealmSpecialtyPoints <= 0)
                return false;
            List<RealmAbility> available = RealmAbilityTraining.GetAvailableAbilities(this);
            bool trained = false;
            while (RealmSpecialtyPoints > 0)
            {
                RealmAbility selected = null;
                int selectedLevel = int.MaxValue;
                int selectedPriority = int.MinValue;
                foreach (RealmAbility candidate in available)
                {
                    int level = RealmAbilityTraining.GetTrainedLevel(this, candidate.KeyName);
                    RealmAbilityTrainingResult status = RealmAbilityTraining.Check(this, candidate, level + 1, out _);
                    if (status is not (RealmAbilityTrainingResult.Success or RealmAbilityTrainingResult.InsufficientPoints))
                        continue;
                    int priority = RealmTrainingPriority(candidate);
                    if (level > selectedLevel || (level == selectedLevel && priority <= selectedPriority))
                        continue;
                    selected = candidate;
                    selectedLevel = level;
                    selectedPriority = priority;
                }
                // Keep points for the preferred next purchase, rather than spending them on a filler.
                if (selected == null || RealmAbilityTraining.TryTrain(this, selected, selectedLevel + 1, out _)
                    != RealmAbilityTrainingResult.Success)
                    break;
                trained = true;
                RefreshSpecDependantSkills(false);
                Brain.ForgetSpells();
            }
            return trained;
        }

        private int RealmTrainingPriority(RealmAbility ability)
        {
            // Preferences rank the trainer's full catalogue; they never filter out available RAs.
            if (ability is PurgeAbility)
                return 1000;
            if (ability is RAStatEnhancer stat)
            {
                bool casting = Role is BotRole.Caster or BotRole.Healer;
                return stat.Property switch
                {
                    eProperty.Dexterity => 700,
                    eProperty.Acuity when casting => 700,
                    eProperty.Strength when !casting && Role != BotRole.Archer => 700,
                    eProperty.Quickness when !casting => 650,
                    eProperty.Constitution => 600,
                    _ => 200
                };
            }
            return ability is TimedRealmAbility ? 750 : 500;
        }
    }

    public sealed partial class BotBrain
    {
        private long _nextRealmTrainingCheck;
        private long _nextCombatAbility;
        private readonly List<(Ability Ability, string Key, Spell Spell)> _combatAbilities = new();
        private long? _abilitiesCachedAt;
        private (int Points, byte Level, int ClassId, BotRole Role)? _lastRealmTraining;

        private void CheckRealmAbilityTraining(long now)
        {
            if (!_bot.IsAutonomous || now < _nextRealmTrainingCheck || GroupIsFighting() || _bot.IsCasting)
                return;
            _nextRealmTrainingCheck = now + 30_000;
            var state = (Points: _bot.RealmSpecialtyPoints, Level: _bot.Level, ClassId: _bot.CharacterClass.ID, Role: _bot.Role);
            if (_lastRealmTraining == state)
                return;
            if (state.Points > 0)
                _bot.TrainRealmAbilities();
            state.Points = _bot.RealmSpecialtyPoints;
            _lastRealmTraining = state;
        }

        private void CacheCombatAbilities(List<(Skill, Skill)> skills)
        {
            _combatAbilities.Clear();
            foreach (var skill in skills)
            {
                if (skill.Item1 is not Ability ability)
                    continue;
                var handler = SkillBase.GetAbilityActionHandler(ability.KeyName) as SpellCastingAbilityHandler;
                if (handler != null && handler.Spell == null)
                    continue;
                _combatAbilities.Add((ability, BotPlayer.RealmAbilityKey(ability), handler?.Spell));
            }
            _abilitiesCachedAt = _spellsCachedAt;
        }

        private bool TryCombatAbility(GameLiving target, long now)
        {
            if (now < _nextCombatAbility || !_bot.IsAlive || _bot.Stance == BotStance.Passive
                || (target == null && !GroupIsFighting() && !_bot.IsMezzed && !_bot.IsStunned))
                return false;

            if (_abilitiesCachedAt != _spellsCachedAt || !_abilitiesCachedAt.HasValue)
                CacheCombatAbilities(_bot.GetAllUsableSkills(true));

            // Purge takes precedence over resources and damage, regardless of skill-list order.
            for (int pass = 0; pass < 2; pass++)
            {
                foreach (var entry in _combatAbilities)
                {
                    Ability ability = entry.Ability;
                    bool purge = entry.Key.Equals("Purge", StringComparison.OrdinalIgnoreCase);
                    if (purge != (pass == 0) || _bot.GetSkillDisabledDuration(ability) > 0
                        || (entry.Spell != null && _bot.GetSkillDisabledDuration(entry.Spell) > 0)
                        || !ShouldUseCombatAbility(entry.Key, target))
                        continue;
                    if (target != null)
                    {
                        _bot.TargetObject = target;
                        Face(target);
                    }
                    StandUp();
                    _bot.castingComponent.RequestUseAbility(ability);
                    // Failed handler preconditions must not flood the request queue or starve combat.
                    _nextCombatAbility = now + 1500;
                    LastTactic = $"using {ability.Name}";
                    return true;
                }
            }
            return false;
        }

        private bool ShouldUseCombatAbility(string key, GameLiving target)
        {
            if (key.Equals("Purge", StringComparison.OrdinalIgnoreCase))
                return _bot.IsMezzed || _bot.IsStunned || _bot.IsDiseased || _bot.IsPoisoned
                    || EffectListService.GetEffectOnTarget(_bot, eEffect.MovementSpeedDebuff) != null;
            if (_bot.IsMezzed || _bot.IsStunned || _bot.IsCasting)
                return false;

            switch (key)
            {
                case "IgnorePain":
                    return _bot.HealthPercent <= 45;
                case "RagingPower":
                    return _bot.MaxMana > 0 && _bot.ManaPercent <= 35;
                case "SecondWind":
                    return _bot.EndurancePercent <= 25;
                case "MasteryOfConcentration":
                    return _bot.Role is BotRole.Caster or BotRole.Healer && _bot.ManaPercent >= 25
                        && _bot.GetInterruptRemainingDuration() > 0;
                case "BarrierOfFortitude":
                case "BedazzlingAura":
                case "SoldiersBarricade":
                case "BunkerOfFaith":
                    return GroupNeedsCombatAbility(65)
                        && !_bot.TempProperties.GetProperty<bool>(BarrierOfFortitudeAbility.BofBaSb);
                case "AmelioratingMelodies":
                    return GroupNeedsCombatAbility(55);
                case "Charge":
                    return target != null && _bot.Role is BotRole.Tank or BotRole.Melee
                        && !_bot.IsWithinRadius(target, 400) && _bot.IsWithinRadius(target, 1500)
                        && (!ServerProperties.Properties.ENABLE_CHARGE_TARGET || target is GamePlayer);
                case Abilities.Stag:
                    return _bot.HealthPercent <= 65;
                case Abilities.Berserk:
                case Abilities.Triple_Wield:
                case Abilities.DirtyTricks:
                    return target != null && _bot.IsWithinRadius(target, 250);
                case Abilities.Flurry:
                    return target is GamePlayer or GameKeepGuard or GameSupplyCampGuard or GameCampSiegeMerchant
                        && _bot.IsWithinRadius(target, 135);
                case Abilities.Fury:
                    return target != null && _bot.HealthPercent <= 65;
                case Abilities.Rampage:
                    return target != null && _bot.IsWithinRadius(target, 250);
                default:
                    return false;
            }
        }

        private bool GroupNeedsCombatAbility(int healthPercent)
        {
            foreach (GameLiving member in GroupMembers())
            {
                if (member.IsAlive && member.HealthPercent <= healthPercent && _bot.IsWithinRadius(member, 1500))
                    return true;
            }
            return false;
        }

        private bool GroupIsFighting()
        {
            foreach (GameLiving member in GroupMembers())
            {
                if (member.IsAlive && member.CurrentRegion == _bot.CurrentRegion
                    && (_bot.IsAutonomous && member is GamePlayer player ? BotParty.IsFighting(player) : member.InCombat))
                    return true;
            }
            return false;
        }
    }
}
