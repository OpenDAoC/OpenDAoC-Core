using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Effects;
using DOL.GS.PacketHandler;

namespace DOL.GS.Spells
{
    [SpellHandler(eSpellType.Bladeturn)]
    public class BladeturnSpellHandler : SpellHandler
    {
        public override string ShortDescription => $"Creates a 'bubble' that absorbs the damage of a single melee hit{GetFrequencyAndDurationSuffix()}.";

        public BladeturnSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) {}

        public override List<GameLiving> SelectTargets(GameObject castTarget)
        {
            List<GameLiving> targets = base.SelectTargets(castTarget);

            if (targets == null || Spell.Value <= 0 || targets.Count <= Spell.Value)
                return targets;

            // Woodspirit Sheath subspells store how many allies to protect in Spell.Value (2..7).
            // Keep the entities nearest to the detonation point; whether live used closest or random is unverified.
            GameObject origin = castTarget ?? Caster;
            int maxTargets = (int) Spell.Value;

            for (int i = 0; i < maxTargets; i++)
            {
                int nearestIndex = i;
                int nearestDistance = targets[i].GetDistanceTo(origin);

                for (int j = i + 1; j < targets.Count; j++)
                {
                    int distance = targets[j].GetDistanceTo(origin);

                    if (distance < nearestDistance)
                    {
                        nearestIndex = j;
                        nearestDistance = distance;
                    }
                }

                if (nearestIndex != i)
                    (targets[i], targets[nearestIndex]) = (targets[nearestIndex], targets[i]);
            }

            targets.RemoveRange(maxTargets, targets.Count - maxTargets);
            return targets;
        }

        public override ECSGameSpellEffect CreateECSEffect(in ECSGameEffectInitParams initParams)
        {
            return ECSGameEffectFactory.Create(initParams, static (in i) => new BladeturnECSGameEffect(i));
        }

        public override void FinishSpellCast(GameLiving target)
        {
            m_caster.Mana -= PowerCost(target);
            base.FinishSpellCast(target);
        }

        public override void OnEffectStart(GameSpellEffect effect) { }

        public override int OnEffectExpires(GameSpellEffect effect, bool noMessages)
        {
            return 0;
        }

        public override DbPlayerXEffect GetSavedEffect(GameSpellEffect e)
        {
            return new()
            {
                Var1 = Spell.ID,
                Duration = e.RemainingTime,
                IsHandler = true,
                Var2 = (int) (Spell.Value * e.Effectiveness),
                SpellLine = SpellLine.KeyName
            };
        }

        public override int OnRestoredEffectExpires(GameSpellEffect effect, int[] vars, bool noMessages)
        {
            if (!noMessages && Spell.Pulse == 0)
            {
                MessageToLiving(effect.Owner, Spell.Message3, eChatType.CT_SpellExpires);
                Message.SystemToArea(effect.Owner, Util.MakeSentence(Spell.Message4, effect.Owner.GetName(0, false)), eChatType.CT_SpellExpires, effect.Owner);
            }

            return 0;
        }
    }
}
