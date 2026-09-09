using System;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.Scripts;
using System.Collections.Generic;
using System.Numerics;
using OpenDAoC.Pathing;

namespace DOL.GS
{
	public class GameSiegeBlueprint : GameInventoryItem
	{
		private const int RAM_DOOR_PLACEMENT_DISTANCE = 500;
		private const int KEEP_COMPONENT_CLEARANCE = 500;
		private const int TERRAIN_SURFACE_Z_TOLERANCE = 96;
		private const int TERRAIN_SURFACE_SEARCH_DEPTH = 4096;
		private const int FIELD_SIEGE_PLACEMENT_DISTANCE = 500;
		private static readonly EDtPolyFlags[] TerrainSurfaceFilters =
		[
			EDtPolyFlags.All ^ EDtPolyFlags.Disabled ^ EDtPolyFlags.Door,
			EDtPolyFlags.BlockingWall | EDtPolyFlags.BlockingDoor
		];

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
			string blueprintId = GetBlueprintId(siegeType, level);
			DbItemTemplate template = StartDbCache.GetItemTemplate(blueprintId);

			if (template == null)
			{
				template = new DbItemTemplate
				{
					Id_nb = blueprintId,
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
			}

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

		private static GameKeepDoor FindNearestValidRamDoor(GamePlayer player, KeepArea keepArea)
		{
			if (player == null || keepArea?.Keep == null)
				return null;

			GameKeepDoor nearestDoor = null;
			long nearestDistanceSquared = long.MaxValue;

			foreach (GameKeepDoor door in keepArea.Keep.Doors.Values)
			{
				if (door == null
					|| !door.IsAttackableDoor
					|| door.Health <= 0
					|| !GameServer.ServerRules.IsAllowedToAttack(player, door, true))
					continue;

				long deltaX = (long)player.X - door.X;
				long deltaY = (long)player.Y - door.Y;
				long distanceSquared = deltaX * deltaX + deltaY * deltaY;
				if (nearestDoor == null || distanceSquared < nearestDistanceSquared)
				{
					nearestDistanceSquared = distanceSquared;
					nearestDoor = door;
				}
			}

			return nearestDoor;
		}

		private static bool IsTooCloseToKeepComponent(GamePlayer player)
		{
			Zone zone = player?.CurrentZone;
			if (zone == null)
				return false;

			// Query the current position instead of relying on the player's cached areas.
			// The returned list is tick-pooled, so this does not allocate per blueprint use.
			List<IArea> currentAreas = zone.GetAreasOfSpot(player, false);
			bool insideKeepArea = false;

			try
			{
				for (int i = 0; i < currentAreas.Count; i++)
				{
					if (currentAreas[i] is not KeepArea keepArea || keepArea.Keep?.KeepComponents == null)
						continue;

					insideKeepArea = true;
					List<GameKeepComponent> components = keepArea.Keep.KeepComponents;
					for (int componentIndex = 0; componentIndex < components.Count; componentIndex++)
					{
						GameKeepComponent component = components[componentIndex];
						if (component != null && component.IsWithinRadius(player, KEEP_COMPONENT_CLEARANCE, true))
							return true;
					}
				}

				return insideKeepArea && IsOnKeepStructureSurface(player);
			}
			finally
			{
				currentAreas.Clear();
			}
		}

		private static bool IsOnKeepStructureSurface(GamePlayer player)
		{
			Zone zone = player.CurrentZone;
			if (zone == null || !zone.IsPathfindingEnabled)
				return false;

			Vector3 position = new(player.X, player.Y, player.Z);
			if (PathfindingProvider.Instance.TryGetSurfaceFlags(zone, position, out EDtPolyFlags surfaceFlags)
				&& (surfaceFlags & (EDtPolyFlags.AnyDoor | EDtPolyFlags.BlockingWall)) != 0)
				return true;

			Vector3? terrainFloor = PathfindingProvider.Instance.GetFloorBeneath(
				zone,
				position,
				TERRAIN_SURFACE_SEARCH_DEPTH,
				TerrainSurfaceFilters);

			return terrainFloor.HasValue
				&& player.Z - terrainFloor.Value.Z > TERRAIN_SURFACE_Z_TOLERANCE;
		}

		private static bool IsTooCloseToFieldSiege(GamePlayer player, Point3D placementPosition)
		{
			if (player == null || placementPosition == null)
				return false;

			List<GameNPC> nearbyNpcs = player.GetNPCsInRadius(FIELD_SIEGE_PLACEMENT_DISTANCE);

			bool tooClose = false;
			for (int i = 0; i < nearbyNpcs.Count; i++)
			{
				if (nearbyNpcs[i] is GameSiegeWeapon existingSiege
					&& existingSiege is not GameSiegeRam
					&& existingSiege.HookPoint == null
					&& existingSiege.IsWithinRadius(placementPosition, FIELD_SIEGE_PLACEMENT_DISTANCE, true))
				{
					tooClose = true;
					break;
				}
			}

			nearbyNpcs.Clear();
			return tooClose;
		}

		private static bool HasSameRealmRamAtDoor(GameKeepDoor door, eRealm realm)
		{
			if (door == null)
				return false;

			List<GameNPC> nearbyNpcs = door.GetNPCsInRadius(600);
			try
			{
				for (int i = 0; i < nearbyNpcs.Count; i++)
				{
					if (nearbyNpcs[i] is GameSiegeRam existingRam && existingRam.Realm == realm)
						return true;
				}

				return false;
			}
			finally
			{
				nearbyNpcs.Clear();
			}
		}

		private static GameSiegeWeapon CreateSiegeWeapon(eObjectType siegeType)
		{
			switch (siegeType)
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

			KeepArea enemyKeepArea = null;
			GameKeepDoor ramDoor = null;

			// Rams must be placed inside an enemy keep area.
			if (siegeType == eObjectType.SiegeRam)
			{
				List<IArea> currentAreas = player.CurrentAreas;
				if (currentAreas != null)
				{
					foreach (IArea area in currentAreas)
					{
						if (area is KeepArea keepArea
							&& keepArea.Keep != null
							&& keepArea.Keep.Realm != player.Realm)
						{
							enemyKeepArea = keepArea;
							break;
						}
					}
				}

				if (enemyKeepArea == null)
				{
					player.Out.SendMessage("You must place a ram blueprint inside an enemy keep area!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return true;
				}

				ramDoor = FindNearestValidRamDoor(player, enemyKeepArea);
				if (ramDoor == null)
				{
					player.Out.SendMessage("No valid enemy keep door could be found for this ram!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return true;
				}

				bool hasAvailableDoor = false;
				foreach (GameKeepDoor door in enemyKeepArea.Keep.Doors.Values)
				{
					if (door == null
						|| !door.IsAttackableDoor
						|| door.Health <= 0
						|| !GameServer.ServerRules.IsAllowedToAttack(player, door, true))
						continue;

					if (!HasSameRealmRamAtDoor(door, player.Realm))
					{
						hasAvailableDoor = true;
						break;
					}
				}

				if (!hasAvailableDoor && HasSameRealmRamAtDoor(ramDoor, player.Realm))
				{
					player.Out.SendMessage("There is already a ram at this door!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return true;
				}
			}

			GameKeepDoor nearbyKeepDoor = siegeType == eObjectType.SiegeRam
				? player.IsWithinRadius(ramDoor, RAM_DOOR_PLACEMENT_DISTANCE, true) ? ramDoor : null
				: null;
			Point3D placementPosition;

			if (siegeType == eObjectType.SiegeRam && nearbyKeepDoor != null)
			{
				if (!GameSiegeRam.TryGetDoorDestination(
					player.CurrentZone,
					player.X,
					player.Y,
					GetRamRangeForLevel(SiegeLevel),
					nearbyKeepDoor,
					out placementPosition))
				{
					player.Out.SendMessage("The ram cannot find a safe position to attack that door from.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return true;
				}
			}
			else
			{
				placementPosition = new Point3D(player.X, player.Y, player.Z);
			}

			if (nearbyKeepDoor == null && IsTooCloseToKeepComponent(player))
			{
				player.Out.SendMessage("You cannot place a siege weapon so close to a keep wall.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return true;
			}

			if (siegeType != eObjectType.SiegeRam
				&& IsTooCloseToFieldSiege(player, placementPosition))
			{
				player.Out.SendMessage("You cannot place a siege weapon so close to siege weapon.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return true;
			}

			GameSiegeWeapon siege = CreateSiegeWeapon(siegeType);

			if (siege == null)
			{
				player.Out.SendMessage("Invalid siege blueprint!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return true;
			}

			siege.X = placementPosition.X;
			siege.Y = placementPosition.Y;
			siege.Z = placementPosition.Z;
			siege.Heading = siegeType == eObjectType.SiegeRam && nearbyKeepDoor != null
				? placementPosition.GetHeading(nearbyKeepDoor.X, nearbyKeepDoor.Y)
				: player.Heading;
			siege.CurrentRegion = player.CurrentRegion;
			siege.Realm = player.Realm;
			siege.Level = SiegeLevel;

			switch (siegeType)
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

			if (!siege.AddToWorld())
			{
				player.Out.SendMessage("The siege weapon could not be deployed here.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return true;
			}

			player.Inventory.RemoveCountFromStack(this, 1);
			player.Out.SendMessage($"You deployed a {siege.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			return true;
		}
	}
}
