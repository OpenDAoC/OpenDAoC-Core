using System.Collections.Generic;
using System.Linq;
using DOL.GS.RealmAbilities;
using DOL.GS.ServerProperties;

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
    ///
    /// Shoot/Throw (for classes without a real Crossbow/Shortbow/Thrown Weapons spec to hook a SpellLine to,
    /// e.g. Infiltrator/Hero/Blademaster/Mercenary/Warden/Shadowblade/Berserker, who get weapon permission
    /// via a flat class-career 'Weaponry: X' ability instead) follow the same placeholder-spec pattern, gated
    /// on 'HasAbility' rather than RA ownership. Classes that DO have a real spec (Armsman/Crossbows,
    /// Warrior/Thrown Weapons) also get the same 'Weaponry: X' ability via their own class-career pseudo-spec,
    /// so this single check covers every capable class uniformly — no need to special-case the two spec-backed
    /// classes separately.
    ///
    /// Crossbow and Shortbow get their own placeholder spec/line pair (rather than sharing one, even though
    /// both grant the same "Shoot" spell) so each shows under its own spellbook header ("Crossbow"/"Shortbow")
    /// instead of a shared generic one — a player who only has one of the two abilities only sees that header.
    /// </summary>
    public static class HybridArcherySpellLineSync
    {
        public const string LongshotSpecKeyName = "HybridArchery_Longshot";
        public const string VolleySpecKeyName = "HybridArchery_Volley";
        public const string CrossbowSpecKeyName = "HybridArchery_Crossbow";
        public const string ShortbowSpecKeyName = "HybridArchery_Shortbow";
        public const string ThrowSpecKeyName = "HybridArchery_Throw";

        private const int LongshotSpecId = 90001;
        private const int VolleySpecId = 90002;
        private const int CrossbowSpecId = 90003;
        private const int ShortbowSpecId = 90004;
        private const int ThrowSpecId = 90005;

        public static void Sync(GamePlayer player)
        {
            // [BT] While the kill switch is off, none of these RA-/ability-gated placeholders should exist —
            // not just "can't be cast" (that's handled separately in HybridRangedShotSpellHandler.CheckBeginCast)
            // but genuinely absent from the spellbook and trainer window, same as if the feature didn't exist.
            // Strip any that got granted while it was previously enabled, and don't grant any new ones. GMs/
            // Admins are exempt, same as the casting-time check, so staff can still test with it off for players.
            if (!Properties.ENABLE_HYBRID_ARCHERY && player.Client.Account.PrivLevel < (uint) ePrivLevel.GM)
            {
                player.RemoveSpecialization(LongshotSpecKeyName);
                player.RemoveSpecialization(VolleySpecKeyName);
                player.RemoveSpecialization(CrossbowSpecKeyName);
                player.RemoveSpecialization(ShortbowSpecKeyName);
                player.RemoveSpecialization(ThrowSpecKeyName);
                return;
            }

            List<RealmAbility> realmAbilities = player.GetRealmAbilities();

            if (realmAbilities.Any(ra => ra is AtlasOF_Longshot))
                GrantSpec(player, LongshotSpecKeyName, LongshotSpecId);

            if (realmAbilities.Any(ra => ra is AtlasOF_Volley))
                GrantSpec(player, VolleySpecKeyName, VolleySpecId);

            if (player.HasAbility(Abilities.Weapon_Crossbow))
                GrantSpec(player, CrossbowSpecKeyName, CrossbowSpecId);

            if (player.HasAbility(Abilities.Weapon_Shortbows))
                GrantSpec(player, ShortbowSpecKeyName, ShortbowSpecId);

            if (player.HasAbility(Abilities.Weapon_Thrown))
                GrantSpec(player, ThrowSpecKeyName, ThrowSpecId);
        }

        private static void GrantSpec(GamePlayer player, string specKeyName, int specId)
        {
            if (player.GetSpecList().Any(sp => sp.KeyName == specKeyName))
                return;

            player.AddSpecialization(new UntrainableSpecialization(specKeyName, "Abilities", 0, specId));
        }
    }
}
