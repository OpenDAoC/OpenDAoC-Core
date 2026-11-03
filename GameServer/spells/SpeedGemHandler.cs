using DOL.GS.Effects;
using DOL.Database;
using System;
using System.Collections.Generic;
using System.Linq;
using DOL.AI.Brain;
using DOL.GS.PacketHandler;

namespace DOL.GS.Spells
{
	/// <summary>
	/// Increases the target's movement speed.
	/// </summary>
	[SpellHandler(eSpellType.SpeedGem)]
	public class SpeedGemHandler : SpeedEnhancementSpellHandler
	{
		private const ushort SECONDEFFECT = 2086;
		private const int GROUP_AND_PET_RANGE = 1000;
		private const int DEFAULT_SPEED_GEM_POST_COMBAT_GRACE = 5; // seconds

		/// <summary>
		/// Select all targets for this spell - group members and pets within 1000 radius
		/// </summary>
		public override List<GameLiving> SelectTargets(GameObject castTarget)
		{
			var targets = new List<GameLiving>();
			var groupMembers = Caster.Group?.GetMembersInTheGroup() ?? (Caster as NecromancerPet)?.Owner.Group?.GetMembersInTheGroup();

			if (groupMembers == null)
			{
				targets.Add(Caster);
				AddPetsInRange(targets, Caster);
			}
			else
			{
				foreach (GameLiving living in groupMembers)
				{
					if (Caster.IsWithinRadius(living, GROUP_AND_PET_RANGE))
					{
						targets.Add(living);
					}
					AddPetsInRange(targets, living);
				}
			}

			return targets;
		}

		/// <summary>
		/// Add pets in range
		/// </summary>
		private void AddPetsInRange(List<GameLiving> targets, GameLiving owner)
		{
			IControlledBrain controlledBrain = owner.ControlledBrain;

			if (controlledBrain != null && Caster.IsWithinRadius(controlledBrain.Body, GROUP_AND_PET_RANGE))
			{
				targets.Add(controlledBrain.Body);
			}

			IControlledBrain[] subControlledBrains = controlledBrain?.Body.ControlledNpcList;
			if (subControlledBrains != null)
			{
				foreach (IControlledBrain subControlledBrain in subControlledBrains.Where(x => x != null && Caster.IsWithinRadius(x.Body, GROUP_AND_PET_RANGE)))
					targets.Add(subControlledBrain.Body);
			}
		}

		/// <summary>
		/// called after normal spell cast is completed and effect has to be started
		/// </summary>
		public override void FinishSpellCast(GameLiving target)
		{
			base.FinishSpellCast(target);
			foreach (GamePlayer player in Caster.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
				player.Out.SendSpellCastAnimation(Caster, SECONDEFFECT, 20);
		}

		protected override int CalculateEffectDuration(GameLiving target)
		{
			return Spell.Duration;
		}

		public override DbPlayerXEffect GetSavedEffect(GameSpellEffect e)
		{
			DbPlayerXEffect eff = new DbPlayerXEffect();
			eff.Var1 = Spell.ID;
			eff.Duration = e.RemainingTime;
			eff.IsHandler = true;
			eff.SpellLine = SpellLine.KeyName;
			return eff;
		}

		public override void OnEffectRestored(GameSpellEffect effect, int[] vars)
		{
			OnEffectStart(effect);
		}

		public override int OnRestoredEffectExpires(GameSpellEffect effect, int[] vars, bool noMessages)
		{
			return OnEffectExpires(effect, false);
		}

		/// <summary>
		/// Override to prevent use during any combat and enforce PvP grace period
		/// Blocks use during any combat (PvE or PvP), and for a duration after PvP combat ends
		/// No grace period is applied after PvE combat
		/// </summary>
		public override bool CheckBeginCast(GameLiving selectedTarget)
		{
			if (Caster is not GamePlayer player)
				return base.CheckBeginCast(selectedTarget);

			// Block during PvE combat
			if (Caster.InCombatPvE && !Caster.InCombatPvP)
			{
				player.Out.SendMessage(
					"You cannot use the Speed Gem while in combat!",
					eChatType.CT_Important,
					eChatLoc.CL_SystemWindow);
				return false;
			}

			// Block during PvP combat
			if (Caster.InCombatPvP)
			{
				player.Out.SendMessage(
					"You cannot use the Speed Gem while in combat!",
					eChatType.CT_Important,
					eChatLoc.CL_SystemWindow);
				return false;
			}

			// Block for grace period after PvP combat
			// Combat duration (10s) + grace period (5s) = 15s total
			int totalBlockMs = (GameLiving.IN_COMBAT_DURATION + DEFAULT_SPEED_GEM_POST_COMBAT_GRACE * 1000);

			if (Caster.InCombatPvPInLast(totalBlockMs))
			{
				long lastCombatTick = Math.Max(Caster.LastAttackTickPvP, Caster.LastAttackedByEnemyTickPvP);
				long combatEndTime = lastCombatTick + GameLiving.IN_COMBAT_DURATION;
				int secondsRemaining = (int)Math.Ceiling((combatEndTime + DEFAULT_SPEED_GEM_POST_COMBAT_GRACE * 1000 - GameLoop.GameLoopTime) / 1000.0);

				player.Out.SendMessage(
					$"You must wait {secondsRemaining}s after PvP combat ends to use the Speed Gem.",
					eChatType.CT_Important,
					eChatLoc.CL_SystemWindow);
				return false;
			}

			return base.CheckBeginCast(selectedTarget);
		}

		/// <summary>
		/// The spell handler constructor
		/// </summary>
		/// <param name="caster"></param>
		/// <param name="spell"></param>
		/// <param name="line"></param>
		public SpeedGemHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }
	}
}



