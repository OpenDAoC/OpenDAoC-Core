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

		private const byte DEFAULT_SIEGE_LEVEL = 3;

		public byte SiegeLevel => GetSiegeLevelFromId(Template.Id_nb);

		public GameSiegeBlueprint() : base() { }

		public GameSiegeBlueprint(DbItemTemplate template) : base(template) { }

		public GameSiegeBlueprint(DbItemUnique template) : base(template) { }

		public GameSiegeBlueprint(DbInventoryItem item) : base(item) { }

		public static GameSiegeBlueprint Create(eObjectType siegeType, byte level = DEFAULT_SIEGE_LEVEL)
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

			// A database template without the blueprint ClassType would make a plain item.
			return GameInventoryItem.Create(template) as GameSiegeBlueprint ?? new GameSiegeBlueprint(template);
		}

		private static string GetBlueprintId(eObjectType siegeType, byte level)
		{
			string baseId = siegeType switch
			{
				eObjectType.SiegeRam => "siege_ram_blueprint",
				eObjectType.SiegeBalista => "siege_ballista_blueprint",
				eObjectType.SiegeCatapult => "siege_catapult_blueprint",
				eObjectType.SiegePalintone => "siege_palintone_blueprint",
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
				eObjectType.SiegePalintone => "Palintone",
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
			if (id.Contains("palintone")) return eObjectType.SiegePalintone;
			if (id.Contains("trebuchet")) return eObjectType.SiegeTrebuchet;
			if (id.Contains("cauldron")) return eObjectType.SiegeCauldron;
			return eObjectType.GenericItem;
		}

		private static byte GetSiegeLevelFromId(string id)
		{
			if (GetSiegeTypeFromId(id) == eObjectType.SiegeRam
				&& byte.TryParse(id[(id.LastIndexOf('_') + 1)..], out byte level)
				&& level <= DEFAULT_SIEGE_LEVEL)
				return level;

			return DEFAULT_SIEGE_LEVEL;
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
				if ((nearbyNpcs[i] is GameSiegeWeapon { HookPoint: null } and not GameSiegeRam
						|| nearbyNpcs[i] is GameSiegeBuildSite { SiegeType: not eObjectType.SiegeRam })
					&& nearbyNpcs[i].IsWithinRadius(placementPosition, FIELD_SIEGE_PLACEMENT_DISTANCE, true))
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
					if ((nearbyNpcs[i] is GameSiegeRam || nearbyNpcs[i] is GameSiegeBuildSite { SiegeType: eObjectType.SiegeRam })
						&& nearbyNpcs[i].Realm == realm)
						return true;
				}

				return false;
			}
			finally
			{
				nearbyNpcs.Clear();
			}
		}

		public override void Delve(List<string> delve, GamePlayer player)
		{
			base.Delve(delve, player);

			eObjectType siegeType = GetSiegeTypeFromId(Template.Id_nb);
			if (siegeType == eObjectType.GenericItem)
				return;

			string siegeName = GetSiegeName(siegeType, SiegeLevel);
			delve.Add(" ");
			delve.Add($"Siege Blueprint: {siegeName}");

			if (siegeType == eObjectType.SiegeCauldron)
			{
				delve.Add("Use it to deploy the cauldron at once. It needs no supplies.");
				return;
			}

			delve.Add($"Supplies needed to build: {GameSiegeBuildSite.GetResourceCost(siegeType, SiegeLevel)}");
			delve.Add(" ");
			delve.Add(siegeType == eObjectType.SiegeRam
				? "Use it inside an enemy keep area, near the door you want to attack, to place a build site."
				: "Use it in the frontier, away from keep walls and other siege weapons, to place a build site.");
			delve.Add("Right-click the build site to add supplies. Supplies you carry are used first, then your realm's stores at the nearby keep or camp.");
			delve.Add($"The {siegeName} is built once the site has all its supplies.");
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

			GameMovingObject deployed;

			if (siegeType == eObjectType.SiegeCauldron)
			{
				deployed = new GameSiegeCauldron
				{
					Name = "cauldron of boiling oil",
					Model = 0xA2F,
					Level = SiegeLevel
				};
			}
			else
			{
				deployed = new GameSiegeBuildSite
				{
					SiegeType = siegeType,
					SiegeLevel = SiegeLevel,
					ResourcesRequired = GameSiegeBuildSite.GetResourceCost(siegeType, SiegeLevel),
					PlacedById = player.ObjectId,
					PlacedByName = player.Name,
					Name = $"{GetSiegeName(siegeType, SiegeLevel)} Build Site"
				};
			}

			deployed.X = placementPosition.X;
			deployed.Y = placementPosition.Y;
			deployed.Z = placementPosition.Z;
			deployed.Heading = siegeType == eObjectType.SiegeRam && nearbyKeepDoor != null
				? placementPosition.GetHeading(nearbyKeepDoor.X, nearbyKeepDoor.Y)
				: player.Heading;
			deployed.CurrentRegion = player.CurrentRegion;
			deployed.Realm = player.Realm;

			if (!deployed.AddToWorld())
			{
				player.Out.SendMessage("The siege weapon could not be deployed here.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return true;
			}

			player.Inventory.RemoveCountFromStack(this, 1);

			if (deployed is GameSiegeBuildSite buildSite)
				player.Out.SendMessage($"You placed a {buildSite.Name}. It needs {buildSite.ResourcesRequired} supplies to build.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			else
				player.Out.SendMessage($"You deployed a {deployed.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			return true;
		}
	}
}
