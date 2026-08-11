using System.Collections.Generic;
using System.Linq;
using DOL.GS.RealmAbilities;

namespace DOL.GS.Spells
{
    /// <summary>
    /// Unlike Standard Shot / Critical Shot / Rapid Fire (auto-granted via bow spec level, like a normal spec
    /// spell line), the hybrid Longshot/Volley spells must stay hidden from the player's spell list until
    /// they've actually spent realm points on the real 'AtlasOF_Longshot'/'AtlasOF_Volley' RA.
    ///
    /// The client's spell list is built entirely by walking the player's *specializations*
    /// ('GamePlayerUtils.UpdateUsableListSpells' iterates 'player.GetSpecList()' and calls
    /// 'spec.GetSpellLinesForLiving()') — a spell line added directly via 'GamePlayer.AddSpellLine' without a
    /// backing specialization never surfaces there. So each RA-gated spell gets its own placeholder,
    /// untrainable specialization ('HybridArchery_Longshot'/'HybridArchery_Volley' in the 'Specialization'
    /// table) that this class grants once the real RA is owned; the matching 'SpellLine' row's 'Spec' column
    /// points at that specialization so the existing spec-walking machinery picks it up for free.
    ///
    /// Ownership must be checked via 'GetRealmAbilities()', not 'GetAbility&lt;T&gt;()' — the latter reads
    /// 'm_abilities', while 'GamePlayer.AddRealmAbility' (called on RA purchase) only updates the separate
    /// 'm_realmAbilities' list.
    ///
    /// Called after a realm ability purchase and whenever spec-dependant skills are refreshed (login, respec,
    /// trainer visit, level up).
    /// </summary>
    public static class HybridArcherySpellLineSync
    {
        public const string LongshotSpecKeyName = "HybridArchery_Longshot";
        public const string VolleySpecKeyName = "HybridArchery_Volley";

        private const int LongshotSpecId = 90001;
        private const int VolleySpecId = 90002;

        public static void Sync(GamePlayer player)
        {
            List<RealmAbility> realmAbilities = player.GetRealmAbilities();

            if (realmAbilities.Any(ra => ra is AtlasOF_Longshot))
                GrantSpec(player, LongshotSpecKeyName, LongshotSpecId);

            if (realmAbilities.Any(ra => ra is AtlasOF_Volley))
                GrantSpec(player, VolleySpecKeyName, VolleySpecId);
        }

        private static void GrantSpec(GamePlayer player, string specKeyName, int specId)
        {
            if (player.GetSpecList().Any(sp => sp.KeyName == specKeyName))
                return;

            player.AddSpecialization(new UntrainableSpecialization(specKeyName, "Abilities", 0, specId));
        }
    }
}
