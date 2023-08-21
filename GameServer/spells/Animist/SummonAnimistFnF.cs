using DOL.AI.Brain;
using DOL.GS.Effects;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.Language;

namespace DOL.GS.Spells
{
    /// <summary>
    /// Summon a fnf animist pet.
    /// </summary>
    [SpellHandler(eSpellType.SummonAnimistFnF)]
    public class SummonAnimistFnF : SummonAnimistPet
    {
        public SummonAnimistFnF(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }

        public override bool CheckBeginCast(GameLiving selectedTarget)
        {
			if (Caster.GroundTarget == null)
			{
				if (Caster is GamePlayer)
					MessageToCaster(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "SummonAnimistPet.CheckBeginCast.GroundTargetNull"), eChatType.CT_SpellResisted);
				return false;
			}

			if (!Caster.GroundTargetInView)
			{
				if (Caster is GamePlayer)
					MessageToCaster(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "SummonAnimistPet.CheckBeginCast.GroundTargetNotInView"), eChatType.CT_SpellResisted);
				return false;
			}

			if (!Caster.IsWithinRadius(Caster.GroundTarget, CalculateSpellRange()))
			{
				if (Caster is GamePlayer)
					MessageToCaster(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "SummonAnimistPet.CheckBeginCast.GroundTargetNotInSpellRange"), eChatType.CT_SpellResisted);
				return false;
			}
            
            if (Caster.ControlledBrain is {IsMainPet: true} && Caster.ControlledBrain.WalkState != eWalkState.Stay)
            {
                MessageToCaster("Your main pet has awakened and you cannot focus on controlling lesser turrets at this time.", eChatType.CT_SpellResisted);
                return false;
            }
			
            int nCount = 0;

            Region rgn = WorldMgr.GetRegion(Caster.CurrentRegion.ID);

            if (rgn == null || rgn.GetZone(Caster.GroundTarget.X, Caster.GroundTarget.Y) == null)
            {
                if (Caster is GamePlayer)
                    MessageToCaster(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "SummonAnimistFnF.CheckBeginCast.NoGroundTarget"), eChatType.CT_SpellResisted);
                return false;
            }

            //Limit the height of FnF Shrooms if in a keep area
            foreach (AbstractArea area in rgn.GetAreasOfSpot(Caster.GroundTarget))
            {
                if (area is KeepArea)
                {
                    if (Caster.GroundTarget.Z - Caster.Z > 200)
                    {
                        if (Caster is GamePlayer)
                            MessageToCaster("Cannot summon a turret this high near a keep!", eChatType.CT_SpellResisted);
                        return false;
                    }

                }
            }

            foreach (GameNPC npc in Caster.CurrentRegion.GetNPCsInRadius(Caster.GroundTarget, (ushort)Properties.TURRET_AREA_CAP_RADIUS))
            {
                if (npc.Brain is TurretFNFBrain)
                    nCount++;
            }

            if (nCount >= Properties.TURRET_AREA_CAP_COUNT)
            {
                if (Caster is GamePlayer)
                    MessageToCaster(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "SummonAnimistFnF.CheckBeginCast.TurretAreaCap"), eChatType.CT_SpellResisted);
                return false;
            }

            if (Caster.PetCount >= Properties.TURRET_PLAYER_CAP_COUNT)
            {
                if (Caster is GamePlayer)
                    MessageToCaster(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "SummonAnimistFnF.CheckBeginCast.TurretPlayerCap"), eChatType.CT_SpellResisted);
                return false;
            }

            return base.CheckBeginCast(selectedTarget);
        }

        public override void ApplyEffectOnTarget(GameLiving target)
        {
            base.ApplyEffectOnTarget(target);

            if (Spell.SubSpellID > 0 && m_pet.Spells != null && SkillBase.GetSpellByID(Spell.SubSpellID) != null)
            {
                m_pet.Spells.Add(SkillBase.GetSpellByID(Spell.SubSpellID));
            }

            if (m_pet.Spells.Count > 0)
            {
                //[Ganrod] Nidel: Set only one spell.
                (m_pet as TurretPet).TurretSpell = m_pet.Spells[0] as Spell;
            }

			(m_pet.Brain as TurretBrain).IsMainPet = false;
			Caster.UpdatePetCount(true);
		}

		protected override void SetBrainToOwner(IControlledBrain brain) { }

		/// <summary>
		/// When an applied effect expires.
		/// Duration spells only.
		/// </summary>
		/// <param name="effect">The expired effect</param>
		/// <param name="noMessages">true, when no messages should be sent to player and surrounding</param>
		/// <returns>immunity duration in milliseconds</returns>
		public override int OnEffectExpires(GameSpellEffect effect, bool noMessages)
		{
			Caster.UpdatePetCount(false);
			return base.OnEffectExpires(effect, noMessages);
		}

		protected override GameSummonedPet GetGamePet(INpcTemplate template)
		{
			return new TurretFnfPet(template);
		}

		protected override IControlledBrain GetPetBrain(GameLiving owner)
		{
			return new TurretFNFBrain(owner);
		}

		public override void CastSubSpells(GameLiving target) { }
	}
}
