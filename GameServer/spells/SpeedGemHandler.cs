using DOL.GS.Effects;
using DOL.Database;
using System.Collections.Generic;
using System.Collections.Concurrent;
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
		private const int DEFAULT_SPEED_GEM_POST_COMBAT_GRACE = 10; // seconds

		// Thread-safe tracking using player name/realm as key (avoids keeping player object references)
		// Stores combat exit timestamps for grace period enforcement
		private static readonly ConcurrentDictionary<string, long> _lastCombatExitTime = new();

		/// <summary>
		/// Get a unique key for tracking combat exit times (player name + realm for uniqueness)
		/// </summary>
		private static string GetPlayerTrackingKey(GamePlayer player)
		{
			return $"{player.Name}_{(int)player.Realm}";
		}

		/// <summary>
		/// Clear grace period tracking for a player (called on logout/disconnect)
		/// Ensures players don't carry over grace periods between sessions
		/// </summary>
		public static void ClearGracePeriodTracking(GamePlayer player)
		{
			if (player != null)
			{
				string playerKey = GetPlayerTrackingKey(player);
				_lastCombatExitTime.TryRemove(playerKey, out _);
			}
		}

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
		/// Override to add combat and post-combat grace period checks
		/// Prevents use in combat and for 10 seconds after combat ends
		/// Grace period only applies once per combat exit - subsequent uses after grace expires are allowed
		/// </summary>
		public override bool CheckBeginCast(GameLiving selectedTarget)
		{
			if (Caster is not GamePlayer player)
				return base.CheckBeginCast(selectedTarget);

			string playerKey = GetPlayerTrackingKey(player);

			// Check if currently in combat
			if (Caster.InCombat)
			{
				player.Out.SendMessage(
					"You cannot use the Speed Gem while in combat!",
					eChatType.CT_Important,
					eChatLoc.CL_SystemWindow);
				// Record when they entered combat (if not already recorded)
				// This marks them as "has been in combat this session"
				_lastCombatExitTime.TryAdd(playerKey, 0);
				return false;
			}

			// Not in combat - check if they've ever been in combat this session
			if (!_lastCombatExitTime.TryGetValue(playerKey, out long lastExitTime))
			{
				// Player has never been in combat this session - allow use immediately
				return base.CheckBeginCast(selectedTarget);
			}

			// Player HAS been in combat this session - check grace period
			// If lastExitTime is 0, they just entered combat but haven't exited yet
			// Record the current exit time now
			if (lastExitTime == 0)
			{
				_lastCombatExitTime[playerKey] = GameLoop.GameLoopTime;
			}

			// Check grace period
			int gracePeriodSeconds = DEFAULT_SPEED_GEM_POST_COMBAT_GRACE;
			long gracePeriodMs = gracePeriodSeconds * 1000L;
			long currentTime = GameLoop.GameLoopTime;
			long elapsedMs = currentTime - _lastCombatExitTime[playerKey];

			if (elapsedMs < gracePeriodMs)
			{
				// Still in grace period
				int secondsRemaining = (int)((gracePeriodMs - elapsedMs + 999) / 1000); // Round up for better UX
				player.Out.SendMessage(
					$"You must wait {secondsRemaining}s after combat ends to use the Speed Gem.",
					eChatType.CT_Important,
					eChatLoc.CL_SystemWindow);
				return false;
			}

			// Grace period has passed - allow use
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



