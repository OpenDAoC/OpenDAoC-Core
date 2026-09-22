using DOL.AI.Brain;
using DOL.GS.Effects;
using DOL.GS.PacketHandler;

namespace DOL.GS.Spells
{
	[SpellHandler(eSpellType.SpellcraftSpeedEnhancement)]
	public class SpellcraftSpeedEnhancementSpellHandler : SpeedEnhancementSpellHandler
	{
		public SpellcraftSpeedEnhancementSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }

		public override ECSGameSpellEffect CreateECSEffect(in ECSGameEffectInitParams initParams)
		{
			return ECSGameEffectFactory.Create(initParams, static (in i) => new SpellcraftSpeedEnhancementECSEffect(i));
		}

		public override void ApplyEffectOnTarget(GameLiving target)
		{
			if (target is GamePlayer rvrPlayer && IsInRvRZone(rvrPlayer))
			{
				MessageToLiving(rvrPlayer, "You cannot use this item in an RvR zone.", eChatType.CT_SpellResisted);
				return;
			}

			if (target is GamePlayer player && HasNearbyMonsterWithAggroOn(player))
			{
				MessageToLiving(player, "You cannot use that while nearby monsters are still hunting you!", eChatType.CT_SpellResisted);
				return;
			}

			if (target is GamePlayer speedPlayer && HasActiveNonSpellcraftSpeedBuff(speedPlayer))
			{
				MessageToLiving(speedPlayer, "You already have another speed enhancement effect.", eChatType.CT_SpellResisted);
				return;
			}

			base.ApplyEffectOnTarget(target);
		}

		public override bool HasConflictingEffectWith(ISpellHandler compare)
		{
			if (compare?.Spell == null)
				return false;

			// Check if this is a speed-related spell
			bool isSpeedSpell = compare.Spell.SpellType is eSpellType.SpeedEnhancement
				or eSpellType.SpeedGem
				or eSpellType.SpeedOfTheRealm
				or eSpellType.SpellcraftSpeedEnhancement;

			if (!isSpeedSpell)
				return false;

			// Pulse spells conflict with all other speed buffs
			bool thisIsPulse = Spell.Pulse != 0;
			bool compareIsPulse = compare.Spell.Pulse != 0;

			// If either spell is a pulse, there's a conflict
			if (thisIsPulse || compareIsPulse)
				return true;

			// Both are timed buffs, no conflict (they can coexist)
			return false;
		}

		internal static bool IsInRvRZone(GamePlayer player)
		{
			return player?.CurrentZone?.IsRvR == true || player?.CurrentRegion?.IsRvR == true;
		}

		internal static bool HasNearbyMonsterWithAggroOn(GamePlayer player)
		{
			if (player == null || player.ObjectState != GameObject.eObjectState.Active || !player.IsAlive)
				return false;

			foreach (GameNPC npc in player.GetNPCsInRadius(WorldMgr.VISIBILITY_DISTANCE))
			{
				if (npc.ObjectState != GameObject.eObjectState.Active || !npc.IsAlive || npc.EchoCamp != null)
					continue;

				if (npc.Brain is StandardMobBrain brain && brain.IsInAggroList(player))
					return true;
			}

			return false;
		}

		internal static bool HasActiveNonSpellcraftSpeedBuff(GamePlayer player)
		{
			if (player?.effectListComponent == null)
				return false;

			foreach (ECSGameSpellEffect effect in player.effectListComponent.GetSpellEffects(eEffect.MovementSpeedBuff))
			{
				if (!effect.IsActive)
					continue;

				if (effect.SpellHandler?.Spell?.SpellType is not eSpellType.SpellcraftSpeedEnhancement)
					return true;
			}

			return false;
		}
	}

	public class SpellcraftSpeedEnhancementECSEffect : SpeedEnhancementECSEffect
	{
		public SpellcraftSpeedEnhancementECSEffect(in ECSGameEffectInitParams initParams) : base(initParams) { }

		public override bool Enable()
		{
			if (Owner is GamePlayer rvrPlayer && SpellcraftSpeedEnhancementSpellHandler.IsInRvRZone(rvrPlayer))
				return false;

			if (Owner is GamePlayer player && SpellcraftSpeedEnhancementSpellHandler.HasNearbyMonsterWithAggroOn(player))
				return false;

			if (Owner is GamePlayer speedPlayer && SpellcraftSpeedEnhancementSpellHandler.HasActiveNonSpellcraftSpeedBuff(speedPlayer))
				return false;

			return base.Enable();
		}
	}
}
