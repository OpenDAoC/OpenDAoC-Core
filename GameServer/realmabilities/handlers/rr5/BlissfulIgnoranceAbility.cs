using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Effects;


namespace DOL.GS.RealmAbilities
{
    /// <summary>
    /// Minion Rescue RA
    /// </summary>
    public class BlissfulIgnoranceAbility : TimedRealmAbility
    {
        private const int DURATION = 30 * 1000;

        public BlissfulIgnoranceAbility(DbAbility dba, int level) : base(dba, level) { }

        /// <summary>
        /// Action
        /// </summary>
        /// <param name="living"></param>
        public override void Execute(GameLiving living)
        {
            if (CheckPreconditions(living, DEAD | SITTING | MEZZED | STUNNED)) return;

            GamePlayer player = living as GamePlayer;
            if (player != null)
            {
                // Create new Blissful Ignorance ECS effect
                ECSGameEffectFactory.Create(new(player, DURATION, 1), static (in ECSGameEffectInitParams i) => new BlissfulIgnoranceECSGameEffect(i));
            }
            DisableSkill(living);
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
