using System;
using System.Collections.Generic;
using System.Linq;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
	public class GameSiegeBuildSite : GameMovingObject
	{
		public eObjectType SiegeType { get; set; }
		public byte SiegeLevel { get; set; }
		public int SuppliesContributed { get; set; }
		public int SuppliesRequired { get; set; }
		public Dictionary<string, int> Contributors { get; set; }
		public GamePlayer Placer { get; set; }
		public string ItemId { get; set; }

		// Stealing state tracking
		public bool IsStealingInProgress { get; set; }
		public GamePlayer StealingPlayer { get; set; }

		// Cache the nearby keep for this build site
		private AbstractGameKeep _nearbyKeep;
		private bool _nearbyKeepChecked;

		private const int KEEP_SUPPLY_RANGE = 3000; // Distance from keep lord to access supplies

		public GameSiegeBuildSite() : base(new BlankBrain())
		{
			Contributors = new Dictionary<string, int>();
			SuppliesContributed = 0;
			Model = 3479;
		}

		public override int MaxHealth
		{
			get
			{
				// MaxHealth is proportional to build progress
				int completedSiegeHealth = GetCompletedSiegeHealth(SiegeType, SiegeLevel);

				if (SuppliesRequired <= 0)
					return Math.Max(1, completedSiegeHealth / 100); // 1% minimum

				double progressRatio = (double)SuppliesContributed / SuppliesRequired;
				return Math.Max(1, (int)(completedSiegeHealth * progressRatio)); // Always at least 1 HP
			}
		}

		private int GetCompletedSiegeHealth(eObjectType siegeType, byte level)
		{
			if (siegeType == eObjectType.SiegeRam)
			{
				return level switch
				{
					0 => Properties.SIEGE_HEALTH_RAM_MINI,
					1 => Properties.SIEGE_HEALTH_RAM_LIGHT,
					2 => Properties.SIEGE_HEALTH_RAM_MEDIUM,
					3 => Properties.SIEGE_HEALTH_RAM_HEAVY,
					_ => Properties.SIEGE_HEALTH_RAM_MINI
				};
			}

			return siegeType switch
			{
				eObjectType.SiegeBalista => Properties.SIEGE_HEALTH_BALLISTA,
				eObjectType.SiegeCatapult => Properties.SIEGE_HEALTH_CATAPULT,
				eObjectType.SiegeTrebuchet => Properties.SIEGE_HEALTH_TREBUCHET,
				eObjectType.SiegeCauldron => Properties.SIEGE_HEALTH_CAULDRON,
				_ => 10000
			};
		}

		public override bool AddToWorld()
		{
			if (!base.AddToWorld())
				return false;

			// Initialize health to match MaxHealth (which is proportional to build progress)
			Health = MaxHealth;
			return true;
		}

		// Find the nearest friendly keep within range (used for defensive siege)
		private AbstractGameKeep GetNearbyFriendlyKeep()
		{
			if (_nearbyKeepChecked)
				return _nearbyKeep;

			_nearbyKeepChecked = true;

			var keeps = GameServer.KeepManager.GetKeepsOfRegion(CurrentRegionID);
			if (keeps == null)
				return null;

			foreach (var keep in keeps)
			{
				if (keep.Realm != Realm)
					continue;

				// Check distance from keep lord
				var lord = keep.Guards.Values.FirstOrDefault(g => g is GuardLord);
				if (lord != null && IsWithinRadius(lord, KEEP_SUPPLY_RANGE))
				{
					_nearbyKeep = keep;
					return keep;
				}
			}

			return null;
		}

		// Check combined player + keep supplies
		private int GetTotalAvailableSupplies(GamePlayer player)
		{
			int playerSupplies = SupplyCurrency.GetPlayerSupplies(player);
			var keep = GetNearbyFriendlyKeep();
			int keepSupplies = keep != null ? KeepSupplyStorage.GetSupplies(keep) : 0;
			return playerSupplies + keepSupplies;
		}

		// Consume supplies from player first, then keep
		private bool ConsumeSupplies(GamePlayer player, int amount, out string source)
		{
			int playerSupplies = SupplyCurrency.GetPlayerSupplies(player);

			if (playerSupplies >= amount)
			{
				SupplyCurrency.RemoveSupplies(player, amount);
				source = "inventory";
				return true;
			}

			var keep = GetNearbyFriendlyKeep();
			if (keep == null)
			{
				source = null;
				return false;
			}

			int keepSupplies = KeepSupplyStorage.GetSupplies(keep);
			int totalAvailable = playerSupplies + keepSupplies;

			if (totalAvailable < amount)
			{
				source = null;
				return false;
			}

			// Consume from player first, then keep for remainder
			int fromPlayer = playerSupplies;
			int fromKeep = amount - fromPlayer;

			if (fromPlayer > 0)
				SupplyCurrency.RemoveSupplies(player, fromPlayer);

			if (fromKeep > 0)
				KeepSupplyStorage.RemoveSupplies(keep, fromKeep);

			if (fromPlayer > 0 && fromKeep > 0)
				source = $"inventory ({fromPlayer}) and keep ({fromKeep})";
			else if (fromKeep > 0)
				source = "keep";
			else
				source = "inventory";

			return true;
		}

		public override bool Interact(GamePlayer player)
		{
			if (!base.Interact(player))
				return false;

			// Enemy players can steal supplies
			if (player.Realm != Realm)
			{
				StartStealing(player);
				return true;
			}

			// Friendly players contribute supplies
			StartContribution(player);
			return true;
		}

		private void StartContribution(GamePlayer player)
		{
			int playerSupplies = SupplyCurrency.GetPlayerSupplies(player);
			int totalAvailable = GetTotalAvailableSupplies(player);
			int needed = SuppliesRequired - SuppliesContributed;

			var keep = GetNearbyFriendlyKeep();
			int keepSupplies = keep != null ? KeepSupplyStorage.GetSupplies(keep) : 0;

			if (totalAvailable == 0)
			{
				player.Out.SendMessage($"=== Siege Blueprint: {GetSiegeName()} ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				player.Out.SendMessage($"Progress: {SuppliesContributed}/{SuppliesRequired} supplies", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				player.Out.SendMessage($"Remaining: {needed} supplies needed", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				if (keep != null)
					player.Out.SendMessage($"No supplies available! (You: {playerSupplies}, Keep: {keepSupplies})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				else
					player.Out.SendMessage("You have no supplies to contribute!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			int toContribute = Math.Min(totalAvailable, needed);
			ContributeSupplies(player, toContribute);
		}

		private void StartStealing(GamePlayer player)
		{
			// Edge case: Already stealing in progress
			if (IsStealingInProgress)
			{
				player.Out.SendMessage($"Someone is already stealing from this {GetSiegeName()} blueprint!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			// Edge case: No supplies available
			if (SuppliesContributed <= 0)
			{
				player.Out.SendMessage($"There are no supplies to steal from this {GetSiegeName()} blueprint!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			// Edge case: Player at capacity
			int playerCapacity = SupplyCurrency.GetPlayerCapacity(player);
			int playerCurrent = SupplyCurrency.GetPlayerSupplies(player);
			int playerAvailableSpace = playerCapacity - playerCurrent;

			if (playerAvailableSpace <= 0)
			{
				player.Out.SendMessage("You can't carry any more supplies!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			// Combat check
			if (player.InCombat)
			{
				player.Out.SendMessage("You cannot steal supplies while in combat!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			// Stealth check
			if (player.IsStealthed)
			{
				player.Out.SendMessage("You cannot steal supplies while stealthed!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			// Start the stealing timer
			IsStealingInProgress = true;
			StealingPlayer = player;

			player.Out.SendMessage($"You begin stealing supplies from the {GetSiegeName()} blueprint...", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			var stealTimer = new StealingTimer(this, player);
			stealTimer.Start(1);
		}

		private void ContributeSupplies(GamePlayer player, int amount)
		{
			if (amount <= 0)
			{
				player.Out.SendMessage("Amount must be greater than 0.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			int totalAvailable = GetTotalAvailableSupplies(player);
			if (totalAvailable < amount)
			{
				var keep = GetNearbyFriendlyKeep();
				int playerSupplies = SupplyCurrency.GetPlayerSupplies(player);
				int keepSupplies = keep != null ? KeepSupplyStorage.GetSupplies(keep) : 0;

				if (keep != null)
					player.Out.SendMessage($"Not enough supplies! (You: {playerSupplies}, Keep: {keepSupplies}, Need: {amount})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				else
					player.Out.SendMessage("You don't have enough supplies!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (SuppliesContributed >= SuppliesRequired)
			{
				player.Out.SendMessage("This blueprint is already fully funded!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			int needed = SuppliesRequired - SuppliesContributed;
			int toAdd = Math.Min(amount, needed);

			if (!ConsumeSupplies(player, toAdd, out string source))
			{
				player.Out.SendMessage("Failed to consume supplies!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			// Calculate health increase based on MaxHealth change (preserves any damage taken)
			int oldMaxHealth = MaxHealth;

			SuppliesContributed += toAdd;
			Contributors[player.InternalID] = Contributors.GetValueOrDefault(player.InternalID, 0) + toAdd;

			// MaxHealth increases with build progress, add the difference to current health
			int newMaxHealth = MaxHealth;
			int healthIncrease = newMaxHealth - oldMaxHealth;
			Health = Math.Min(Health + healthIncrease, MaxHealth);

			BroadcastToNearby($"{player.Name} contributed {toAdd} supplies to the {GetSiegeName()} blueprint.", player);
			player.Out.SendMessage($"You contributed {toAdd} supplies from {source}. Progress: {SuppliesContributed}/{SuppliesRequired}", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			if (SuppliesContributed >= SuppliesRequired)
			{
				BuildSiege(player);
			}
		}

		public void BuildSiege(GamePlayer player)
		{
			if (SuppliesContributed < SuppliesRequired)
			{
				player.Out.SendMessage("Blueprint is not fully funded yet!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			GameSiegeWeapon siege = CreateSiegeWeapon();
			if (siege == null)
			{
				player.Out.SendMessage("Failed to create siege weapon!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			siege.X = X;
			siege.Y = Y;
			siege.Z = Z;
			siege.Heading = Heading;
			siege.CurrentRegion = CurrentRegion;
			siege.Realm = Realm;
			siege.Level = SiegeLevel;

			switch (SiegeType)
			{
				case eObjectType.SiegeRam:
					switch (SiegeLevel)
					{
						case 0:
							siege.Name = "mini siege ram";
							siege.Model = 2605;
							break;
						case 1:
							siege.Name = "light siege ram";
							siege.Model = 2600;
							break;
						case 2:
							siege.Name = "medium siege ram";
							siege.Model = 2601;
							break;
						case 3:
							siege.Name = "heavy siege ram";
							siege.Model = 2602;
							break;
					}
					break;

				case eObjectType.SiegeBalista:
					siege.Name = "field ballista";
					siege.Model = 0x0A55;
					break;

				case eObjectType.SiegeCatapult:
					siege.Name = "catapult";
					siege.Model = 0xA26;
					break;

				case eObjectType.SiegeTrebuchet:
					siege.Name = "trebuchet";
					siege.Model = 0xA2E;
					break;

				case eObjectType.SiegeCauldron:
					siege.Name = "cauldron of boiling oil";
					siege.Model = 0xA2F;
					break;
			}

			siege.AddToWorld();

			BroadcastToNearby($"{player.Name} constructed a {GetSiegeName()}!", player);
			player.Out.SendMessage($"You constructed the {GetSiegeName()}!", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			RemoveFromWorld();
			Delete();
		}

		private GameSiegeWeapon CreateSiegeWeapon()
		{
			switch (SiegeType)
			{
				case eObjectType.SiegeBalista:
					return new GameSiegeBallista();
				case eObjectType.SiegeCatapult:
					return new GameSiegeCatapult();
				case eObjectType.SiegeCauldron:
					return new GameSiegeCauldron();
				case eObjectType.SiegeRam:
					return new GameSiegeRam();
				case eObjectType.SiegeTrebuchet:
					return new GameSiegeTrebuchet();
				default:
					return null;
			}
		}

		private string GetSiegeName()
		{
			return SiegeType switch
			{
				eObjectType.SiegeBalista => "Ballista",
				eObjectType.SiegeCatapult => "Catapult",
				eObjectType.SiegeCauldron => "Cauldron of Boiling Oil",
				eObjectType.SiegeRam => "Siege Ram",
				eObjectType.SiegeTrebuchet => "Trebuchet",
				_ => "Siege Weapon"
			};
		}

		private void BroadcastToNearby(string message, GamePlayer excludePlayer = null)
		{
			foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
			{
				if (player.Realm == Realm && player != excludePlayer)
				{
					player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
				}
			}
		}

		private void BroadcastToAll(string message, GamePlayer excludePlayer = null)
		{
			foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
			{
				if (player != excludePlayer)
				{
					player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
				}
			}
		}

		private void CancelStealing(string reason)
		{
			if (!IsStealingInProgress)
				return;

			if (StealingPlayer != null)
			{
				StealingPlayer.Out.SendMessage($"Your theft was interrupted: {reason}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}

			IsStealingInProgress = false;
			StealingPlayer = null;
		}

		private void OnStealingComplete(GamePlayer thief)
		{
			// Calculate amount to steal
			int playerCapacity = SupplyCurrency.GetPlayerCapacity(thief);
			int playerCurrent = SupplyCurrency.GetPlayerSupplies(thief);
			int playerAvailableSpace = playerCapacity - playerCurrent;
			int amountToSteal = Math.Min(SuppliesContributed, playerAvailableSpace);

			// Safety check (should not happen, but defensive programming)
			if (amountToSteal <= 0)
			{
				IsStealingInProgress = false;
				StealingPlayer = null;
				thief.Out.SendMessage("There are no supplies left to steal!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			// Calculate health decrease BEFORE changing SuppliesContributed
			int oldMaxHealth = MaxHealth;

			// Remove supplies from build site
			SuppliesContributed -= amountToSteal;

			// Add supplies to thief
			SupplyCurrency.AddSupplies(thief, amountToSteal);

			// Update health proportionally
			int newMaxHealth = MaxHealth;
			int healthDecrease = oldMaxHealth - newMaxHealth;
			Health = Math.Max(1, Health - healthDecrease); // Never go below 1 HP

			// Reset stealing state
			IsStealingInProgress = false;
			StealingPlayer = null;

			// Messages
			thief.Out.SendMessage($"You stole {amountToSteal} supplies from the {GetSiegeName()} blueprint!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
			thief.Out.SendMessage($"Your supplies: {playerCurrent + amountToSteal}/{playerCapacity}", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			// Broadcast to ALL nearby players (no realm filter)
			BroadcastToAll($"{thief.Name} stole {amountToSteal} supplies from the {GetSiegeName()} blueprint!");

			// Update all nearby players to see the health change
			foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
				ClientService.UpdateObjectForPlayer(player, this);
		}

		public override void TakeDamage(GameObject source, eDamageType damageType, int damageAmount, int criticalAmount)
		{
			int oldHealthPercent = HealthPercent;

			base.TakeDamage(source, damageType, damageAmount, criticalAmount);

			// Update nearby players when health percentage changes
			if (oldHealthPercent != HealthPercent)
			{
				foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
					ClientService.UpdateObjectForPlayer(player, this);
			}
		}

		public override void Die(GameObject killer)
		{
			// Cancel any stealing in progress
			CancelStealing("Build site destroyed");

			// Broadcast destruction message to nearby players
			string message = $"The {GetSiegeName()} blueprint has been destroyed!";

			foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.INFO_DISTANCE))
			{
				player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}

			// Clean up and remove from world
			RemoveFromWorld();
			Delete();
		}

		public override void StartHealthRegeneration()
		{
			// Build sites don't regenerate health
		}

		public static int GetSupplyCost(eObjectType siegeType)
		{
			return GetSupplyCost(siegeType, 0);
		}

		public static int GetSupplyCost(eObjectType siegeType, byte level)
		{
			if (siegeType == eObjectType.SiegeRam)
			{
				return level switch
				{
					0 => Properties.SUPPLY_SIEGE_COST_RAM_MINI,
					1 => Properties.SUPPLY_SIEGE_COST_RAM_LIGHT,
					2 => Properties.SUPPLY_SIEGE_COST_RAM_MEDIUM,
					3 => Properties.SUPPLY_SIEGE_COST_RAM_HEAVY,
					_ => Properties.SUPPLY_SIEGE_COST_RAM_HEAVY
				};
			}

			return siegeType switch
			{
				eObjectType.SiegeBalista => Properties.SUPPLY_SIEGE_COST_BALLISTA,
				eObjectType.SiegeCatapult => Properties.SUPPLY_SIEGE_COST_CATAPULT,
				eObjectType.SiegeTrebuchet => Properties.SUPPLY_SIEGE_COST_TREBUCHET,
				eObjectType.SiegeCauldron => Properties.SUPPLY_SIEGE_COST_OIL,
				_ => 25
			};
		}

		private class StealingTimer : ECSGameTimerWrapperBase
		{
			private readonly GameSiegeBuildSite _buildSite;
			private readonly GamePlayer _player;
			private readonly int _stealingTime;
			private int _elapsed;
			private int _lastX;
			private int _lastY;
			private int _lastZ;

			public StealingTimer(GameSiegeBuildSite buildSite, GamePlayer player) : base(player)
			{
				_buildSite = buildSite;
				_player = player;
				_stealingTime = 5000; // 5 seconds
				_elapsed = 0;
				_lastX = player.X;
				_lastY = player.Y;
				_lastZ = player.Z;
			}

			protected override int OnTick(ECSGameTimer timer)
			{
				// Check if player is still valid
				if (_player == null || !_player.IsAlive || _player.ObjectState != GameObject.eObjectState.Active)
				{
					_buildSite.CancelStealing("Player disconnected");
					return 0;
				}

				// Check combat status
				if (_player.InCombat)
				{
					_buildSite.CancelStealing("Entered combat");
					return 0;
				}

				// Check movement (player moved from original position)
				if (_player.X != _lastX || _player.Y != _lastY || _player.Z != _lastZ)
				{
					_buildSite.CancelStealing("You moved");
					return 0;
				}

				// Check stealth
				if (_player.IsStealthed)
				{
					_buildSite.CancelStealing("Entered stealth");
					return 0;
				}

				// Check if build site still exists and has supplies
				if (_buildSite.ObjectState != GameObject.eObjectState.Active || _buildSite.SuppliesContributed <= 0)
				{
					_buildSite.CancelStealing("Target no longer valid");
					return 0;
				}

				// Increment elapsed time
				_elapsed += 1000;

				// Progress message every 2 seconds
				if (_elapsed % 2000 == 0 && _elapsed < _stealingTime)
				{
					int remaining = (_stealingTime - _elapsed) / 1000;
					_player.Out.SendMessage($"Stealing supplies... {remaining} seconds remaining", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				}

				// Complete stealing
				if (_elapsed >= _stealingTime)
				{
					_buildSite.OnStealingComplete(_player);
					return 0; // Stop timer
				}

				return 1000; // Continue ticking every 1 second
			}
		}
	}
}