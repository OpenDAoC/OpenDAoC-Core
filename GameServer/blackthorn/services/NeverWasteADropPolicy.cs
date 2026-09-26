using System.Collections.Generic;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;

namespace DOL.GS
{
    /// <summary>
    /// Carries potion buffs across an RvR death for a player holding
    /// <see cref="EStandingBonus.NeverWasteADrop"/>.
    ///
    /// Every effect is cancelled the moment a player dies, long before they choose between waiting
    /// for a resurrection and releasing, so the bonus cannot simply leave the buffs alone. Instead
    /// the potion buffs are noted just before the death wipe, and if the death turns out to be an
    /// RvR one the note is kept until the player releases, at which point each buff is started
    /// again with whatever time it has left. A resurrection throws the note away.
    ///
    /// A potion buff is any spell effect running off the <see cref="GlobalSpellsLines.Potions_Effects"/>
    /// line, which is also how a barrel's individual stat buffs show up once it has been drunk. A
    /// buff that a stronger class buff has pushed into the disabled state still counts, since its
    /// timer is still running. A buff charge on an item is not a potion and is not kept.
    ///
    /// The timer keeps running while the player lies dead: the expiry is stored as an absolute
    /// game loop tick, so a buff that had twelve minutes left at death and is released on four
    /// minutes later has eight minutes left when it comes back.
    ///
    /// Only a sworn player carries buffs through a death. An unsworn holder still gets the longer
    /// and further stacking potions below, but loses them on dying like anyone else.
    ///
    /// The bonus also makes potions themselves go further: a potion that would run for twenty
    /// minutes runs for thirty instead, and drinking more of the same potion stacks its timer up to
    /// an hour rather than the usual half hour.
    /// </summary>
    public static class NeverWasteADropPolicy
    {
        /// <summary>A buff must have more than this left when the player dies to be kept.</summary>
        public const int MinimumRemainingMs = 10 * 60 * 1000;

        /// <summary>A potion running at least this long is lengthened to <see cref="ExtendedDurationMs"/>.</summary>
        public const int ExtendableDurationMs = 20 * 60 * 1000;

        /// <summary>What a potion long enough to qualify runs for instead.</summary>
        public const int ExtendedDurationMs = 30 * 60 * 1000;

        /// <summary>How far drinking the same potion again can push its timer out.</summary>
        public const int StackingDurationCapMs = 60 * 60 * 1000;

        public readonly struct SavedPotionBuff
        {
            public SavedPotionBuff(int spellId, double effectiveness, long expireTick)
            {
                SpellId = spellId;
                Effectiveness = effectiveness;
                ExpireTick = expireTick;
            }

            public int SpellId { get; }
            public double Effectiveness { get; }
            public long ExpireTick { get; }
        }

        /// <summary>Whether the player holds the bonus at all, sworn or not.</summary>
        public static bool IsHeldBy(GamePlayer player)
        {
            return player != null && RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.NeverWasteADrop, value: out _);
        }

        /// <summary>
        /// How long a potion the player is drinking should run for. A potion that would already run
        /// longer than the extension is left alone, so the bonus never shortens anything.
        /// </summary>
        public static int ExtendPotionDuration(GamePlayer player, int durationMs)
        {
            if (durationMs < ExtendableDurationMs || durationMs >= ExtendedDurationMs || !IsHeldBy(player))
                return durationMs;

            return ExtendedDurationMs;
        }

        /// <summary>How far this player may stack a potion's timer by drinking more of it.</summary>
        public static int GetStackingDurationCap(GamePlayer player)
        {
            int serverCap = ServerProperties.Properties.POTION_STACKING_DURATION_CAP;
            return IsHeldBy(player) && StackingDurationCapMs > serverCap ? StackingDurationCapMs : serverCap;
        }

        /// <summary>
        /// The potion buffs worth keeping, or null when there are none or the player is not a sworn
        /// holder of the bonus. Call this before the death wipe; nothing is allocated for a player
        /// who does not qualify, which is nearly everyone who dies.
        /// </summary>
        public static List<SavedPotionBuff> Snapshot(GamePlayer player)
        {
            if (!IsHeldBy(player) || !RealmStandingBonusMgr.IsSwornToCurrentRealm(player))
                return null;

            List<SavedPotionBuff> saved = null;
            long now = GameLoop.GameLoopTime;
            List<ECSGameSpellEffect> effects = player.effectListComponent.GetSpellEffects();

            for (int index = 0; index < effects.Count; index++)
            {
                ECSGameSpellEffect effect = effects[index];

                if (!IsPotionBuff(effect) || effect.ExpireTick - now <= MinimumRemainingMs)
                    continue;

                saved ??= new List<SavedPotionBuff>();
                saved.Add(new SavedPotionBuff(spellId: effect.SpellHandler.Spell.ID, effectiveness: effect.Effectiveness, expireTick: effect.ExpireTick));
            }

            return saved;
        }

        /// <summary>
        /// Whether a death, once the server has classified it, is one the bonus covers. Only an
        /// RvR death qualifies, and a duel is excluded because the server files a duel loss under
        /// RvR as well.
        /// </summary>
        public static bool IsCoveredDeath(GamePlayer player)
        {
            return player.DeathType is eDeathType.RvR && player.ReleaseType is not eReleaseType.Duel;
        }

        /// <summary>
        /// Starts each saved buff again on a player who has just released, with the time it has
        /// left. A buff whose timer ran out while the player lay dead is skipped.
        /// </summary>
        public static void Restore(GamePlayer player, List<SavedPotionBuff> saved)
        {
            if (player == null || saved == null || saved.Count == 0 || !player.IsAlive)
                return;

            SpellLine potionLine = SkillBase.GetSpellLine(GlobalSpellsLines.Potions_Effects);

            if (potionLine == null)
                return;

            long now = GameLoop.GameLoopTime;
            int restored = 0;

            for (int index = 0; index < saved.Count; index++)
            {
                SavedPotionBuff buff = saved[index];
                long remaining = buff.ExpireTick - now;

                if (remaining <= 0)
                    continue;

                Spell spell = SkillBase.FindSpell(buff.SpellId, potionLine);

                if (spell == null)
                    continue;

                ISpellHandler handler = ScriptMgr.CreateSpellHandler(player, spell, potionLine);

                if (handler == null)
                    continue;

                // The duration is handed straight to the effect rather than written onto the spell,
                // which is shared by every player who ever drinks the same potion.
                handler.CreateECSEffect(new ECSGameEffectInitParams(Target: player, Duration: (int) remaining, Effectiveness: buff.Effectiveness, SpellHandler: handler));
                restored++;
            }

            if (restored > 0)
                player.Out.SendMessage("Never Waste a Drop: your potion buffs have survived your death.", eChatType.CT_Spell, eChatLoc.CL_SystemWindow);
        }

        private static bool IsPotionBuff(ECSGameSpellEffect effect)
        {
            if (effect is ECSPulseEffect or ECSImmunityEffect || effect.Duration <= 0)
                return false;

            ISpellHandler handler = effect.SpellHandler;
            return handler?.Spell != null && handler.SpellLine?.KeyName == GlobalSpellsLines.Potions_Effects && handler.HasPositiveEffect;
        }
    }
}
