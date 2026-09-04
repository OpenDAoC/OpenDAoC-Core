using DOL.AI.Brain;
using DOL.GS.PacketHandler;

namespace DOL.GS.Spells
{
    /// <summary>
    /// Calls a temporary service NPC into the field for the caster's realm. The three realm standing
    /// summons differ only in who answers, so the shape of the cast lives here: a flat cast time that
    /// no amount of casting speed shortens, no power cost, and one recast timer shared across all
    /// three through the spells' shared timer group.
    ///
    /// <see cref="Spell.Value"/> holds the base NPC template id and the caster's realm is added to it,
    /// so each summon owns a block of templates laid out in the order of <see cref="eRealm"/>: base
    /// plus one for Albion, plus two for Midgard, plus three for Hibernia.
    /// </summary>
    public abstract class StandingSummonSpellHandler : SpellHandler
    {
        protected StandingSummonSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }

        /// <summary>The NPC this summon places, before its template is applied.</summary>
        protected abstract GameNPC CreateNpc();

        /// <summary>The cast is deliberately flat, so dexterity and haste never shorten it.</summary>
        public override int CalculateCastingTime()
        {
            return Spell.CastTime;
        }

        public override bool CheckBeginCast(GameLiving selectedTarget)
        {
            if (Caster is not GamePlayer player)
                return false;

            if (!RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.SummonNpc, value: out _))
            {
                MessageToCaster("Your realm standing does not let you call for help.", eChatType.CT_SpellResisted);
                return false;
            }

            if (player.InCombat)
            {
                MessageToCaster("You cannot call for help while in combat.", eChatType.CT_SpellResisted);
                return false;
            }

            return base.CheckBeginCast(selectedTarget);
        }

        public override void ApplyEffectOnTarget(GameLiving target)
        {
            if (Caster is not GamePlayer player)
                return;

            NpcTemplate template = NpcTemplateMgr.GetTemplate((int) Spell.Value + (int) player.Realm);

            if (template == null)
            {
                MessageToCaster("Nobody answers your call.", eChatType.CT_SpellResisted);
                return;
            }

            GameNPC npc = CreateNpc();

            // Set before loading the template: a blank brain left in place is what keeps the summon
            // from ever taking an interest in anyone, of any realm.
            npc.SetOwnBrain(new BlankBrain());
            npc.LoadTemplate(template);

            if (npc is IStandingSummonedNpc summoned)
                summoned.SummonerRealm = player.Realm;

            Point2D point = player.GetPointFromHeading(player.Heading, 64);
            npc.X = point.X;
            npc.Y = point.Y;
            npc.Z = player.Z;
            npc.Heading = (ushort) ((player.Heading + 2048) % 4096);
            npc.CurrentRegion = player.CurrentRegion;
            npc.Realm = player.Realm;
            npc.Flags |= GameNPC.eFlags.PEACE;

            if (!npc.AddToWorld())
            {
                MessageToCaster("There is no room here for anyone to answer.", eChatType.CT_SpellResisted);
                return;
            }

            StandingSummonedNpc.StartLifetime(npc, Spell.Duration);

            // No impact effect on purpose. The spell's ClientEffect already carries the casting
            // animation, and the summon is meant to arrive quietly rather than with a flash.
            MessageToCaster($"{npc.GetName(0, true)} answers your call.", eChatType.CT_Spell);
        }

        public override bool HasConflictingEffectWith(ISpellHandler compare)
        {
            return false;
        }
    }

    [SpellHandler(eSpellType.SummonStandingMerchant)]
    public class SummonStandingMerchantSpellHandler : StandingSummonSpellHandler
    {
        public SummonStandingMerchantSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }

        protected override GameNPC CreateNpc()
        {
            return new StandingSummonedMerchant();
        }
    }

    [SpellHandler(eSpellType.SummonStandingVaultKeeper)]
    public class SummonStandingVaultKeeperSpellHandler : StandingSummonSpellHandler
    {
        public SummonStandingVaultKeeperSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }

        protected override GameNPC CreateNpc()
        {
            return new StandingSummonedVaultKeeper();
        }
    }

    [SpellHandler(eSpellType.SummonStandingAccountVaultKeeper)]
    public class SummonStandingAccountVaultKeeperSpellHandler : StandingSummonSpellHandler
    {
        public SummonStandingAccountVaultKeeperSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }

        protected override GameNPC CreateNpc()
        {
            return new StandingSummonedAccountVaultKeeper();
        }
    }
}
