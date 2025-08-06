using System.Collections.Generic;
using DOL.GS.Spells;

namespace DOL.GS
{
    public class BlissfulIgnoranceECSGameEffect : ECSGameAbilityEffect
    {
        private HashSet<eSpellType> usedSpellTypes;

        public BlissfulIgnoranceECSGameEffect(in ECSGameEffectInitParams initParams)
            : base(initParams)
        {
            EffectType = eEffect.BlissfulIgnorance;
            usedSpellTypes = new HashSet<eSpellType>();
            Start();
        }

        public override ushort Icon => 3068;
        public override string Name => "Blissful Ignorance";
        public override bool HasPositiveEffect => true;

        /// <summary>
        /// Checks if a spell type can be cast for free and marks it as used if so
        /// </summary>
        /// <param name="spellType">The spell type to check</param>
        /// <returns>True if the spell should be cast for free, false if it should cost HP as normal</returns>
        public bool TryUseSpellType(eSpellType spellType)
        {
            if (usedSpellTypes.Contains(spellType))
                return false; // Already used this spell type, costs HP as normal
            
            usedSpellTypes.Add(spellType);
            return true; // First time using this spell type, cast for free
        }
    }
}