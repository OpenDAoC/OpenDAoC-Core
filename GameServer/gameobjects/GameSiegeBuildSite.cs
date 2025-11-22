using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
	public class GameSiegeBuildSite : GameStaticItem
	{
		public eObjectType SiegeType { get; set; }
		public byte SiegeLevel { get; set; }
		public int SuppliesContributed { get; set; }
		public int SuppliesRequired { get; set; }
		public Dictionary<string, int> Contributors { get; set; }
		public GamePlayer Placer { get; set; }
		public string ItemId { get; set; }

		public GameSiegeBuildSite()
		{
			Contributors = new Dictionary<string, int>();
			SuppliesContributed = 0;
			Model = 3479;
		}

		public override bool Interact(GamePlayer player)
		{
			if (!base.Interact(player))
				return false;

			if (player.Realm != Realm)
			{
				player.Out.SendMessage("This siege blueprint belongs to an enemy realm!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}

			StartContribution(player);
			return true;
		}

		private void StartContribution(GamePlayer player)
		{
			int playerSupplies = SupplyCurrency.GetPlayerSupplies(player);
			int needed = SuppliesRequired - SuppliesContributed;

			if (playerSupplies == 0)
			{
				player.Out.SendMessage($"=== Siege Blueprint: {GetSiegeName()} ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				player.Out.SendMessage($"Progress: {SuppliesContributed}/{SuppliesRequired} supplies", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				player.Out.SendMessage($"Remaining: {needed} supplies needed", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				player.Out.SendMessage("You have no supplies to contribute!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			int toContribute = Math.Min(playerSupplies, needed);
			ContributeSupplies(player, toContribute);
		}

		private void ContributeSupplies(GamePlayer player, int amount)
		{
			if (amount <= 0)
			{
				player.Out.SendMessage("Amount must be greater than 0.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (!SupplyCurrency.HasEnoughSupplies(player, amount))
			{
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

			SupplyCurrency.RemoveSupplies(player, toAdd);
			SuppliesContributed += toAdd;

			Contributors[player.InternalID] = Contributors.GetValueOrDefault(player.InternalID, 0) + toAdd;

			BroadcastToNearby($"{player.Name} contributed {toAdd} supplies to the {GetSiegeName()} blueprint.", player);
			player.Out.SendMessage($"You contributed {toAdd} supplies. Progress: {SuppliesContributed}/{SuppliesRequired}", eChatType.CT_System, eChatLoc.CL_SystemWindow);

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
	}
}