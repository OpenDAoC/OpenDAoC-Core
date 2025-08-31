using System.Reflection;
using System.Collections;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.Effects;
using DOL.Database;
using DOL.GS.Spells;

namespace DOL.GS.RealmAbilities
{
    public class AtlasOF_ReflexAttack : TimedRealmAbility
    {
        public AtlasOF_ReflexAttack(DbAbility dba, int level) : base(dba, level) { }

        public const int duration = 30000; // 30 seconds
        public override int MaxLevel { get { return 1; } }
        public override int GetReUseDelay(int level) { return 900; } // 15 mins
        public override int CostForUpgrade(int level) { return 14; }
        public override bool CheckRequirement(GamePlayer player) { return player.Level >= 40; }

        public override void Execute(GameLiving living)
        {
            if (CheckPreconditions(living, DEAD | SITTING | MEZZED | STUNNED)) return;

            ECSGameEffectFactory.Create(new(living, duration, 1), static (in ECSGameEffectInitParams i) => new ReflexAttackECSEffect(i));
            DisableSkill(living);
        }
    }
}
