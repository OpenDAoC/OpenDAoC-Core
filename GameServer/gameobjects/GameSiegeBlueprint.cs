using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
	public class GameSiegeBlueprint : GameInventoryItem
	{
		public byte SiegeLevel
		{
			get => (byte)Template.DPS_AF;
			set => Template.DPS_AF = value;
		}

		public GameSiegeBlueprint() : base() { }

		public GameSiegeBlueprint(DbItemTemplate template) : base(template) { }

		public GameSiegeBlueprint(DbItemUnique template) : base(template) { }

		public GameSiegeBlueprint(DbInventoryItem item) : base(item) { }

		public static GameSiegeBlueprint Create(eObjectType siegeType, byte level = 3)
		{
			string siegeName = GetSiegeName(siegeType, level);

			var template = new DbItemTemplate
			{
				Id_nb = GetBlueprintId(siegeType, level),
				Name = $"{siegeName} Blueprint",
				Level = 1,
				Object_Type = (int)eObjectType.Magical,
				Item_Type = (int)eInventorySlot.FirstBackpack,
				Model = 485,
				IsDropable = true,
				IsPickable = true,
				MaxCount = 1,
				PackSize = 1,
				Quality = 100,
				ClassType = "DOL.GS.GameSiegeBlueprint",
				CanUseEvery = 0
			};

			var item = GameInventoryItem.Create(template) as GameSiegeBlueprint;
			if (item != null)
			{
				item.SiegeLevel = level;
			}

			return item;
		}

		private static string GetBlueprintId(eObjectType siegeType, byte level)
		{
			string baseId = siegeType switch
			{
				eObjectType.SiegeRam => "siege_ram_blueprint",
				eObjectType.SiegeBalista => "siege_ballista_blueprint",
				eObjectType.SiegeCatapult => "siege_catapult_blueprint",
				eObjectType.SiegeTrebuchet => "siege_trebuchet_blueprint",
				eObjectType.SiegeCauldron => "siege_cauldron_blueprint",
				_ => "siege_blueprint"
			};

			return siegeType == eObjectType.SiegeRam ? $"{baseId}_{level}" : baseId;
		}

		private static string GetSiegeName(eObjectType siegeType, byte level)
		{
			if (siegeType == eObjectType.SiegeRam)
			{
				return level switch
				{
					0 => "Mini Siege Ram",
					1 => "Light Siege Ram",
					2 => "Medium Siege Ram",
					3 => "Heavy Siege Ram",
					_ => "Siege Ram"
				};
			}

			return siegeType switch
			{
				eObjectType.SiegeBalista => "Ballista",
				eObjectType.SiegeCatapult => "Catapult",
				eObjectType.SiegeTrebuchet => "Trebuchet",
				eObjectType.SiegeCauldron => "Cauldron",
				_ => "Siege Weapon"
			};
		}

		private static eObjectType GetSiegeTypeFromId(string id)
		{
			if (id.Contains("ram")) return eObjectType.SiegeRam;
			if (id.Contains("ballista")) return eObjectType.SiegeBalista;
			if (id.Contains("catapult")) return eObjectType.SiegeCatapult;
			if (id.Contains("trebuchet")) return eObjectType.SiegeTrebuchet;
			if (id.Contains("cauldron")) return eObjectType.SiegeCauldron;
			return eObjectType.GenericItem;
		}

		private static int GetRamRangeForLevel(byte level)
		{
			return GameSiegeRam.GetAttackRangeForLevel(level);
		}

		public override bool Use(GamePlayer player)
		{
			if (player == null || player.ObjectState != GameObject.eObjectState.Active)
				return false;

			if (!player.CurrentZone.IsOF || player.CurrentRegion.IsDungeon)
			{
				player.Out.SendMessage("You cannot use siege blueprints here!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return true;
			}

			eObjectType siegeType = GetSiegeTypeFromId(Template.Id_nb);

			if (siegeType == eObjectType.GenericItem)
			{
				player.Out.SendMessage("Invalid siege blueprint!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return true;
			}

			// Rams must be placed within range of an enemy keep door
			if (siegeType == eObjectType.SiegeRam)
			{
				int ramRange = GetRamRangeForLevel(SiegeLevel);
				GameKeepDoor nearestDoor = null;
				int nearestDistance = int.MaxValue;

				foreach (GameKeepDoor door in player.CurrentRegion.GetDoorsInRadius(player, (ushort)(ramRange + 100)))
				{
					if (door is GameKeepDoor keepDoor && GameServer.ServerRules.IsAllowedToAttack(player, keepDoor, true))
					{
						int distance = player.GetDistanceTo(keepDoor);
						if (distance < nearestDistance)
						{
							nearestDistance = distance;
							nearestDoor = keepDoor;
						}
					}
				}

				if (nearestDoor == null || nearestDistance > ramRange)
				{
					player.Out.SendMessage($"You must place a ram blueprint within {ramRange} units of an enemy keep door!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return true;
				}

				// Check for existing rams or ram build sites at this door (limit 1 per door)
				foreach (GameNPC npc in nearestDoor.GetNPCsInRadius(600))
				{
					if (npc is GameSiegeRam existingRam && existingRam.Realm == player.Realm)
					{
						player.Out.SendMessage("There is already a ram at this door!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
						return true;
					}
				}

				foreach (GameObject obj in nearestDoor.GetItemsInRadius(600))
				{
					if (obj is GameSiegeBuildSite {SiegeType: eObjectType.SiegeRam} existingBuild && existingBuild.Realm == player.Realm)
					{
						player.Out.SendMessage("There is already a ram blueprint being built at this door!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
						return true;
					}
				}
			}

			var buildSite = new GameSiegeBuildSite
			{
				SiegeType = siegeType,
				SiegeLevel = SiegeLevel,
				SuppliesRequired = GameSiegeBuildSite.GetSupplyCost(siegeType, SiegeLevel),
				ItemId = Template.Id_nb,
				Placer = player,
				CurrentRegion = player.CurrentRegion,
				Heading = player.Heading,
				X = player.X,
				Y = player.Y,
				Z = player.Z,
				Realm = player.Realm,
				Name = $"{Template.Name} Build Site"
			};

			buildSite.AddToWorld();

			player.Inventory.RemoveCountFromStack(this, 1);
			player.Out.SendMessage($"You placed a {Template.Name} build site. Players can now contribute supplies to build it.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			return true;
		}
	}
}