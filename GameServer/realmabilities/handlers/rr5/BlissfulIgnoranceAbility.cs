using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.Effects;
using DOL.GS.Spells;

namespace DOL.GS.RealmAbilities
{
    public class BlissfulIgnoranceAbility : TimedRealmAbility
    {
        public BlissfulIgnoranceAbility(DbAbility dba, int level) : base(dba, level) { }

        public override void Execute(GameLiving living)
        {
            if (CheckPreconditions(living, DEAD | SITTING | MEZZED | STUNNED)) return;

            if (living is GamePlayer player)
                CreateAllSavageryBuffs(player);

            DisableSkill(living);
        }

        private void CreateAllSavageryBuffs(GamePlayer player)
        {
            SpellLine savageryLine = player.GetSpellLine("Savagery");
            if (savageryLine == null) return;

            var buffSpellTypes = new HashSet<eSpellType>
            {
                eSpellType.SavageEvadeBuff,
                eSpellType.SavageParryBuff,
                eSpellType.SavageCombatSpeedBuff,
                eSpellType.SavageDPSBuff,
                eSpellType.SavageSlashResistanceBuff,
                eSpellType.SavageThrustResistanceBuff,
                eSpellType.SavageCrushResistanceBuff
            };

            List<Spell> savagerySpells = SkillBase.GetSpellList(savageryLine.KeyName);
            if (savagerySpells == null) return;

            foreach (Spell spell in savagerySpells.Where(s => buffSpellTypes.Contains((eSpellType)s.SpellType)))
            {
                var spellHandler = ScriptMgr.CreateSpellHandler(player, spell, savageryLine) as SpellHandler;
                if (spellHandler == null) continue;

                int duration = spellHandler.GetEffectDuration(player);
                double effectiveness = spellHandler.GetBuffDebuffEffectiveness();

                var effect = ECSGameEffectFactory.Create(
                    new ECSGameEffectInitParams(player, duration, effectiveness, spellHandler),
                    static (in ECSGameEffectInitParams i) => new SavageBuffECSGameEffect(i));

                if (effect != null)
                    effect.IsFree = true;
            }
        }

        public override int GetReUseDelay(int level)
        {
            return 600;
        }

        public override int CostForUpgrade(int level)
        {
            return 7;
        }

        public override bool CheckRequirement(GamePlayer player)
        {
            return player.Level >= 40;
        }

        public override int MaxLevel => 1;

        public override void AddEffectsInfo(IList<string> list)
        {
            list.Add("Allows the Savage to fire a single round of each savagery buff without paying any hit point penalty. 30s duration, 5min RUT.");
            list.Add("");
            list.Add("Target: Self");
            list.Add("Duration: 30s");
            list.Add("Casting time: Instant");
        }

    }
}
