using DOL.GS.PacketHandler;

namespace DOL.GS.Spells
{
    [SpellHandler(eSpellType.TurretsRelease)]
    public class TurretsReleaseSpellHandler : SpellHandler
    {
        public override string ShortDescription => "Unsummons all the animist turret(s) in range.";

        public TurretsReleaseSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }

        private GameLiving GetRadiusCenter()
        {
            return Caster.TargetObject is TurretPet turret && turret.Owner == Caster
                ? turret
                : Caster;
        }

        public override bool CheckBeginCast(GameLiving selectedTarget)
        {
            if (Caster is not GamePlayer)
                return false;

            GameLiving center = GetRadiusCenter();
            bool hasTurretInRange = false;

            foreach (GameNPC npc in center.GetNPCsInRadius(Spell.Radius))
            {
                if (npc is TurretPet && npc.IsAlive && Caster.IsControlledNPC(npc))
                {
                    hasTurretInRange = true;
                    break;
                }
            }

            if (!hasTurretInRange)
            {
                MessageToCaster("There are no turrets in range to release.", eChatType.CT_SpellResisted);
                return false;
            }

            return base.CheckBeginCast(selectedTarget);
        }

        public override void FinishSpellCast(GameLiving target)
        {
            m_caster.Mana -= PowerCost(target);
            base.FinishSpellCast(target);
        }

        public override void ApplyEffectOnTarget(GameLiving target)
        {
            // With Spell.Target = Self, 'target' is always the caster.
            // If the caster has one of their own turrets targeted, centre the radius on it instead.
            GameLiving center = GetRadiusCenter();

            if (center.CurrentRegion == null)
                return;

            foreach (GameNPC npc in center.GetNPCsInRadius(Spell.Radius))
            {
                if (npc is not TurretPet || !npc.IsAlive)
                    continue;

                if (Caster.IsControlledNPC(npc))
                    npc.Die(Caster);
            }
        }
    }
}
