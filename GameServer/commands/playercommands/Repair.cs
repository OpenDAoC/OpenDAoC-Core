/*
 * DAWN OF LIGHT - The first free open source DAoC server emulator
 *
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307, USA.
 *
 */

using System;
using System.Linq;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.ServerProperties;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&repair",
		ePrivLevel.Player,
		"You can repair an item when you are a crafter",
		"/repair")]
	public class RepairCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
		private static readonly string[] woodNames = { "rowan", "elm", "oak", "oaken", "ironwood", "heartwood", "runewood", "stonewood", "ebonwood", "dyrwood", "duskwood" };
		private const int repairDuration = 20;

		// Helper to get the keep associated with a repair target
		private static AbstractGameKeep GetKeepFromTarget(GameLiving obj)
		{
			return obj switch
			{
				GameKeepDoor door => door.Component?.Keep,
				GameKeepComponent component => component.Keep,
				_ => null
			};
		}

		// Helper to check if combined player + keep supplies are sufficient
		private static bool HasCombinedSupplies(GamePlayer player, GameLiving obj, int cost)
		{
			int playerSupplies = SupplyCurrency.GetPlayerSupplies(player);
			if (playerSupplies >= cost)
				return true;

			var keep = GetKeepFromTarget(obj);
			if (keep == null)
				return false;

			int keepSupplies = KeepSupplyStorage.GetSupplies(keep);
			return (playerSupplies + keepSupplies) >= cost;
		}

		// Helper to consume supplies from player first, then keep
		private static bool ConsumeSupplies(GamePlayer player, GameLiving obj, int cost, out string source)
		{
			int playerSupplies = SupplyCurrency.GetPlayerSupplies(player);

			if (playerSupplies >= cost)
			{
				SupplyCurrency.RemoveSupplies(player, cost);
				source = "inventory";
				return true;
			}

			var keep = GetKeepFromTarget(obj);
			if (keep == null)
			{
				source = null;
				return false;
			}

			int keepSupplies = KeepSupplyStorage.GetSupplies(keep);
			int totalAvailable = playerSupplies + keepSupplies;

			if (totalAvailable < cost)
			{
				source = null;
				return false;
			}

			// Consume from player first, then keep for remainder
			int fromPlayer = playerSupplies;
			int fromKeep = cost - fromPlayer;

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

		// Helper to get remaining combat time in XmYs format
		private static string GetCombatTimeRemaining(GameLiving obj)
		{
			// Get the most recent combat tick (either PvE or PvP)
			long lastCombatTick = Math.Max(obj.LastCombatTickPvE, obj.LastCombatTickPvP);

			// Calculate remaining time in milliseconds
			long remainingMs = (lastCombatTick + GameLiving.IN_COMBAT_DURATION) - GameLoop.GameLoopTime;

			// Convert to seconds (round up)
			int remainingSeconds = (int)Math.Ceiling(remainingMs / 1000.0);

			// Ensure we don't show negative or zero time
			if (remainingSeconds <= 0)
				remainingSeconds = 1;

			// Format as XmYs
			int minutes = remainingSeconds / 60;
			int seconds = remainingSeconds % 60;

			if (minutes > 0)
				return $"{minutes}m {seconds}s";
			else
				return $"{seconds}s";
		}

		// Helper to get remaining combat time for keeps in XmYs format
		private static string GetCombatTimeRemaining(AbstractGameKeep keep)
		{
			// Calculate remaining time in milliseconds
			long combatTimeoutMs = Properties.KEEP_COMBAT_TIMEOUT_MINUTES * 60 * 1000;
			long remainingMs = (keep.LastAttackedByEnemyTick + combatTimeoutMs) - keep.CurrentRegion.Time;

			// Convert to seconds (round up)
			int remainingSeconds = (int)Math.Ceiling(remainingMs / 1000.0);

			// Ensure we don't show negative or zero time
			if (remainingSeconds <= 0)
				remainingSeconds = 1;

			// Format as XmYs
			int minutes = remainingSeconds / 60;
			int seconds = remainingSeconds % 60;

			if (minutes > 0)
				return $"{minutes}m {seconds}s";
			else
				return $"{seconds}s";
		}

		public void OnCommand(GameClient client, string[] args)
		{
			if (IsSpammingCommand(client.Player, "repair"))
				return;

			WorldInventoryItem item = client.Player.TargetObject as WorldInventoryItem;
			if (item != null)
			{
				client.Player.RepairItem(item.Item);
				return;
			}

			GameKeepDoor door = client.Player.TargetObject as GameKeepDoor;
			if (door != null)
			{
				if (!PreFireChecks(client.Player, door))
					return;
				StartRepair(client.Player, door);
			}

			GameKeepComponent component = client.Player.TargetObject as GameKeepComponent;
			if (component != null)
			{
				if (!PreFireChecks(client.Player, component))
					return;
				StartRepair(client.Player, component);
			}

			GameSiegeWeapon weapon = client.Player.TargetObject as GameSiegeWeapon;
			if (weapon != null)
			{
				if (!PreFireChecks(client.Player, weapon))
					return;
				StartRepair(client.Player, weapon);
			}
		}

		public bool PreFireChecks(GamePlayer player, GameLiving obj)
		{
			if (obj == null)
				return false;

			if (player.Client.Account.PrivLevel > (int)ePrivLevel.Player)
				return true;

			if (player.Realm != obj.Realm)
				return false;

			// if ((obj as GameLiving).InCombat)
			// {
			// 	DisplayMessage(player, "You can't repair object while it is under attack!");
			//	return false;
			// }
			// if (obj is GameKeepDoor)
			// {
			//	GameKeepDoor doorcomponent = obj as GameKeepDoor;
			//	if (doorcomponent.Component.Keep.InCombat)
			//	{
			//		DisplayMessage(player, "You can't repair the keep door while keep is under attack!");
			//		return false;
			//	}
			// }
			// if (obj is IKeepItem)
			// {
			// 	if (obj.CurrentRegion.Time - obj.LastAttackedByEnemyTick <= 60 * 1000)
			// 	{
			// 		DisplayMessage(player, "You can't repair the keep component while it is under attack!");
			// 		return false;
			// 	}
			// }

			if (obj.HealthPercent == 100)
			{
				DisplayMessage(player, "The component is already at full health!");
				return false;
			}

			if (obj is GameKeepComponent)
			{
				GameKeepComponent component = obj as GameKeepComponent;
				if (component.IsRaized)
				{
					DisplayMessage(player, "You cannot repair a raized tower!");
					return false;
				}
			}

			if (obj is GameSiegeWeapon)
			{
				GameSiegeWeapon siegeweapon = obj as GameSiegeWeapon;
				if(siegeweapon.TimesRepaired > 3)
				{
					DisplayMessage(player,"The siegeweapon has decayed beyond repairs!");
					return false;
				}
			}

			if (player.IsCrafting || player.IsSalvagingOrRepairing)
			{
				DisplayMessage(player, "You must end your current action before you repair anything!");
				return false;
			}

			if (player.IsMoving)
			{
				DisplayMessage(player, "You can't repair while moving");
				return false;
			}

			if (!player.IsAlive)
			{
				DisplayMessage(player, "You can't repair while dead.");
				return false;
			}

			if (player.IsSitting)
			{
				DisplayMessage(player, "You can't repair while sitting.");
				return false;
			}

			if (player.InCombat)
			{
				string timeRemaining = GetCombatTimeRemaining(player);
				DisplayMessage(player, $"You can't repair while in combat. ({timeRemaining} remaining)");
				return false;
			}

			if (obj.InCombat)
			{
				string timeRemaining = GetCombatTimeRemaining(obj);
				DisplayMessage(player, $"You can't repair an object under attack. ({timeRemaining} remaining)");
				return false;
			}

			// Check if the keep is in combat for components and doors
			var keep = GetKeepFromTarget(obj);
			if (keep != null && keep.InCombat)
			{
				string timeRemaining = GetCombatTimeRemaining(keep);
				DisplayMessage(player, $"You can't repair while {keep.Name} is under attack! ({timeRemaining} remaining)");
				return false;
			}

			if (!player.IsWithinRadius(obj, WorldMgr.INTERACT_DISTANCE))
			{
				DisplayMessage(player, "You are too far away to repair this component.");
				return false;
			}

			int supplyCost = obj switch
			{
				GameSiegeWeapon => Properties.SUPPLY_REPAIR_COST_SIEGE,
				GameKeepDoor => Properties.SUPPLY_REPAIR_COST_DOOR,
				GameKeepComponent => Properties.SUPPLY_REPAIR_COST_COMPONENT,
				_ => 10 // Fallback
			};

			// Check player supplies first, then fall back to keep supplies for doors/components
			if (!HasCombinedSupplies(player, obj, supplyCost))
			{
				int playerSupplies = SupplyCurrency.GetPlayerSupplies(player);
				int keepSupplies = keep != null ? KeepSupplyStorage.GetSupplies(keep) : 0;

				if (keep != null)
					DisplayMessage(player, $"You need {supplyCost} supplies to repair! (You have {playerSupplies}, keep has {keepSupplies})");
				else
					DisplayMessage(player, $"You need {supplyCost} supplies to repair!");
				return false;
			}

			player.Stealth(false);
			return true;
		}

		public void StartRepair(GamePlayer player, GameLiving obj)
		{
			// Show supply source info at start of repair
			int supplyCost = obj switch
			{
				GameSiegeWeapon => Properties.SUPPLY_REPAIR_COST_SIEGE,
				GameKeepDoor => Properties.SUPPLY_REPAIR_COST_DOOR,
				GameKeepComponent => Properties.SUPPLY_REPAIR_COST_COMPONENT,
				_ => 10
			};

			int playerSupplies = SupplyCurrency.GetPlayerSupplies(player);
			var keep = GetKeepFromTarget(obj);

			if (playerSupplies >= supplyCost)
			{
				DisplayMessage(player, $"Using {supplyCost} supplies from your inventory ({playerSupplies - supplyCost} remaining after repair)");
			}
			else if (keep != null)
			{
				int keepSupplies = KeepSupplyStorage.GetSupplies(keep);
				int fromPlayer = playerSupplies;
				int fromKeep = supplyCost - fromPlayer;
				DisplayMessage(player, $"Using {fromPlayer} from inventory + {fromKeep} from {keep.Name} ({keepSupplies - fromKeep} keep supplies remaining)");
			}

			player.Out.SendTimerWindow("Repairing: " + obj.Name, repairDuration);
			player.CraftTimer = new ECSGameTimer(player);
			player.CraftTimer.Callback = new ECSGameTimer.ECSTimerCallback(Proceed);
			player.CraftTimer.Properties.SetProperty("repair_player", player);
			player.CraftTimer.Properties.SetProperty("repair_target", obj);
			player.CraftTimer.Start(repairDuration * 1000);
		}

		private int Proceed(ECSGameTimer timer)
		{
			GamePlayer player = timer.Properties.GetProperty<GamePlayer>("repair_player");
			GameLiving obj = timer.Properties.GetProperty<GameLiving>("repair_target");

			if (player == null || obj == null)
			{
				if (log.IsWarnEnabled)
					log.Warn("There was a problem getting back the target or player in door/component repair!");
				return 0;
			}

			player.CraftTimer?.Stop();
			player.CraftTimer = null;
			player.Out.SendCloseTimerWindow();

			if (!PreFireChecks(player, obj))
				return 0;

			if (Util.Chance(CalculateRepairChance(player,obj)))
			{
				if (obj is GameKeepDoor)
				{
					GameKeepDoor door = obj as GameKeepDoor;
					int supplyCost = Properties.SUPPLY_REPAIR_COST_DOOR;
					int repairPercent = Properties.SUPPLY_REPAIR_AMOUNT_DOOR;
					if (ConsumeSupplies(player, obj, supplyCost, out string source))
					{
						door.Repair((int)(door.MaxHealth * (repairPercent / 100.0)));
						DisplayMessage(player, $"You successfully repair the door by {repairPercent}%! (used {supplyCost} supplies from {source})");
					}
				}
				else if (obj is GameKeepComponent)
				{
					GameKeepComponent component = obj as GameKeepComponent;
					int supplyCost = Properties.SUPPLY_REPAIR_COST_COMPONENT;
					int repairPercent = Properties.SUPPLY_REPAIR_AMOUNT_COMPONENT;
					if (ConsumeSupplies(player, obj, supplyCost, out string source))
					{
						component.Repair((int)(component.MaxHealth * (repairPercent / 100.0)));
						DisplayMessage(player, $"You successfully repair the component by {repairPercent}%! (used {supplyCost} supplies from {source})");
					}
				}
				else if (obj is GameSiegeWeapon)
				{
					GameSiegeWeapon weapon = obj as GameSiegeWeapon;
					int supplyCost = Properties.SUPPLY_REPAIR_COST_SIEGE;
					int repairPercent = Properties.SUPPLY_REPAIR_AMOUNT_SIEGE;
					if (weapon.Repair((int)(weapon.MaxHealth * (repairPercent / 100.0))))
					{
						// Siege weapons use player supplies only (no keep fallback)
						SupplyCurrency.RemoveSupplies(player, supplyCost);
						DisplayMessage(player, $"You successfully repair the siege weapon by {repairPercent}%!");
					}
					return 0;
				}

				// Award participation points for repairing keep walls
				if (player is BTPlayer btPlayer)
				{
					if (obj is GameKeepDoor door && door.Component?.CurrentZone != null)
					{
						if (door.Component.CurrentZone.ID == 299)
							ThidrankiParticipationService.PlayerRepairsWall(btPlayer);
						else if (door.Component.CurrentZone.IsRvR)
							FrontierParticipationService.PlayerRepairsWall(btPlayer);
					}
					else if (obj is GameKeepComponent component && component.CurrentZone != null)
					{
						if (component.CurrentZone.ID == 299)
							ThidrankiParticipationService.PlayerRepairsWall(btPlayer);
						else if (component.CurrentZone.IsRvR)
							FrontierParticipationService.PlayerRepairsWall(btPlayer);
					}
				}

				// Track wall/door repairs for keep siege activity (5% of max health repaired)
				int repairAmount = 0;
				if (obj is GameKeepDoor door2)
					repairAmount = (int)(door2.MaxHealth * 0.05);
				else if (obj is GameKeepComponent comp2)
					repairAmount = (int)(comp2.MaxHealth * 0.05);

				if (repairAmount > 0)
					KeepSiegeService.TrackSiegeDamage(player, repairAmount);

				/*
				 * - Realm points will now be awarded for successfully repairing a door or outpost piece.
				 * Players will receive approximately 10% of the amount repaired in realm points.
				 * (Note that realm points for repairing a door or outpost piece will not work in the battlegrounds.)
				 */
				// tolakram - we have no idea how many hit points a live door has so this code is not accurate
				// int amount = (finish - start) * obj.Level;  // level of non claimed keep is 4
				// player.GainRealmPoints(Math.Min(150, amount));
			}
			else
			{
				DisplayMessage(player, "You fail to repair the component!");
			}

			return 0;
		}

		private static double CalculateRepairChance(GamePlayer player, GameObject obj)
		{
			if (player.Client.Account.PrivLevel > (int)ePrivLevel.Player)
				return 100;

			double skill = player.GetCraftingSkillValue(eCraftingSkill.WoodWorking);
			int skillneeded = (obj.Level + 1) * 50;
			double chance = skill / skillneeded;
			return chance;
		}

		private static int GetNeededWoodForOneTick(int level)
		{
			switch (level)
			{
				case 0: return 2;
				case 1: return 2;
				case 2: return 44;
				case 3: return 192;
				case 4: return 840; // Might be 832 instead
				case 5: return 3576;
				case 6: return 8640;
				case 7: return 14400;
				case 8: return 27200;
				case 9: return 42432;
				case 10: return 68100;
				default: return 0;
			}
		}
		
		private static int CalculatePlayersWood(GamePlayer player)
		{
			int amount = 0;

			foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
			{
				foreach (string name in woodNames)
				{
					if (item.Name.Replace(" wooden boards", "").ToLower() != name)
						continue;

					int woodvalue = GetWoodValue(item.Name.ToLower());
					amount += item.Count * woodvalue;
					break;
				}
			}

			return amount;
		}

		private static void RemoveWU(GamePlayer player, int woodUnits)
		{
			foreach (var item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
			{
				if (!woodNames.Contains(item.Name.Replace(" wooden boards", "").ToLower()))
					continue;

				if (woodUnits == 0)
					break;

				var woodValue = GetWoodValue(item.Name.ToLower()) * item.Count;
				if (woodValue < woodUnits)
				{
					player.Inventory.RemoveItem(item);
					InventoryLogging.LogInventoryAction(player, "(craft)", eInventoryActionType.Craft, item.Template, item.Count);
					woodUnits -= woodValue;
				}
				else
				{
					var removeCount = (int)Math.Ceiling(woodUnits / (double)GetWoodValue(item.Name.ToLower()));
					player.Inventory.RemoveCountFromStack(item, removeCount);
					InventoryLogging.LogInventoryAction(player, "(craft)", eInventoryActionType.Craft, item.Template, removeCount);
					woodUnits = 0;
				}
			}
			
			// if (item.Count * woodvalue < removeamount)
			// {
			// 	int removecount = removeamount / woodvalue;
			// 	removeamount -= removecount * woodvalue;
			// 	player.Inventory.RemoveCountFromStack(item, removecount);
			// 	
			// }
			// else
			// {
			// 	removeamount -= item.Count * woodvalue;
			// 	player.Inventory.RemoveItem(item);
			// 	InventoryLogging.LogInventoryAction(player, "(craft)", eInventoryActionType.Craft, item.Template, item.Count);
			// }
		}
		
		public static int GetWoodValue(string name)
		{
			switch (name.Replace(" wooden boards", ""))
			{
				case "rowan": return 1;
				case "elm": return 4;
				case "oaken":
				case "oak": return 8;
				case "ironwood": return 16;
				case "heartwood": return 32;
				case "runewood": return 48;
				case "stonewood": return 60;
				case "ebonwood": return 80;
				case "dyrwood": return 104;
				case "duskwood": return 136;
				default: return 0;
			}
		}
	}
}
