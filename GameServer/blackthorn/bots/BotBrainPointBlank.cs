using System;
using System.Numerics;


namespace DOL.GS.Bots
{
    public sealed partial class BotBrain
    {
        /// <summary>A bot with a point-blank nuke runs at a fighting enemy this close to use it.</summary>
        internal const int PointBlankRushRange = 1500;

        /// <summary>What the last point-blank check decided, for /bot debug.</summary>
        public string LastPointBlankInfo { get; private set; } = "not checked yet";

        /// <summary>
        /// Point-blank direct damage (range 0, radius above 0): with one ready and an enemy fighting within
        /// <see cref="PointBlankRushRange"/>, run up to it and cast. Players with these spells play exactly
        /// like this; bots only cast them when something happened to wander into the radius, and casters
        /// stood back at nuke range, so they hardly ever did.
        /// </summary>
        internal bool TryPointBlankRush(GameLiving target, long elapsed)
        {
            if (_pbaes.Count == 0)
                return false;
            if (_bot.IsCasting)
            {
                LastPointBlankInfo = "already casting";
                return false;
            }
            if (_bot.Role == BotRole.Healer && _bot.ManaPercent < HealerNukeManaPercent)
            {
                LastPointBlankInfo = "healer saving power";
                return false;
            }
            if (target == null || !_bot.IsWithinRadius(target, PointBlankRushRange))
            {
                LastPointBlankInfo = "no enemy in range";
                return false;
            }
            // Running into a monster that is not fighting yet would pull everything around it.
            if (target is not GamePlayer && !target.InCombat)
            {
                LastPointBlankInfo = $"{target.Name} is not fighting";
                return false;
            }

            (Spell Spell, SpellLine Line)? choice = BestPointBlank(target);
            if (choice == null)
                return false;

            Spell spell = choice.Value.Spell;
            int castDistance = Math.Max(50, (int) (spell.Radius * 0.7));
            if (!_bot.IsWithinRadius(target, castDistance))
            {
                if (_bot.attackComponent.AttackState)
                    _bot.attackComponent.StopAttack();
                LastTactic = $"running in to {spell.Name} {target.Name}";
                LastPointBlankInfo = LastTactic;
                MoveTowards(new Vector3(target.X, target.Y, target.Z), Math.Max(30, (int) (spell.Radius * 0.4)), elapsed);
                return true;
            }

            StopMoving();
            Face(target);
            if (_bot.attackComponent.AttackState)
                _bot.attackComponent.StopAttack();
            LastTactic = $"point blank {spell.Name}";
            LastPointBlankInfo = LastTactic;
            Cast(spell, choice.Value.Line, target);
            return true;
        }

        /// <summary>
        /// The point-blank direct damage spell to cast at <paramref name="target"/>: affordable, off
        /// cooldown, not locked out by a hit, and not one that would wake a mezzed enemy there. Most damage
        /// per second times the enemies it would hit from the target's spot.
        /// </summary>
        private (Spell Spell, SpellLine Line)? BestPointBlank(GameLiving target)
        {
            (Spell, SpellLine)? best = null;
            double bestScore = 0;
            string reason = "no point blank direct damage spell";
            foreach ((Spell spell, SpellLine line) in _pbaes)
            {
                if (spell.SpellType != eSpellType.DirectDamage || spell.Range != 0 || spell.Radius <= 0)
                    continue;
                if (spell.Power > _bot.Mana)
                {
                    reason = $"out of power for {spell.Name}";
                    continue;
                }
                if (_bot.GetSkillDisabledDuration(spell) > 0)
                {
                    reason = $"{spell.Name} on cooldown";
                    continue;
                }
                if (!NotInterrupted(spell))
                {
                    reason = "interrupted";
                    continue;
                }
                if (MezzedNear(target, (int) spell.Radius))
                {
                    reason = "mezzed enemy nearby";
                    continue;
                }
                double score = DamagePerSecond(spell) * Math.Max(1, EnemiesNear(target, spell.Radius, countCenter: true));
                if (score > bestScore)
                {
                    bestScore = score;
                    best = (spell, line);
                }
            }
            if (best == null)
                LastPointBlankInfo = reason;
            return best;
        }
    }
}
