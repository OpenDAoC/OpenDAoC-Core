using System;
using DOL.AI.Brain;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
	public class GameSiegeBuildSite : GameMovingObject, ISupplyInvested
	{
		public eObjectType SiegeType { get; set; }
		public byte SiegeLevel { get; set; }
		/// <summary>Supplies put in so far.</summary>
		public int ResourcesContributed { get; set; }
		/// <summary>Supplies needed to finish it.</summary>
		public int ResourcesRequired { get; set; }

		public int SuppliesInvested { get => ResourcesContributed; set => ResourcesContributed = value; }
		public string PlacedById { get; set; }
		public string PlacedByName { get; set; }
		public bool RecoveryPaid { get; set; }

		public GameSiegeBuildSite() : base(new BlankBrain())
		{
			Model = 3479;
		}

		public override int MaxHealth
		{
			get
			{
				int completedSiegeHealth = GetCompletedSiegeHealth(SiegeType, SiegeLevel);

				if (ResourcesRequired <= 0)
					return Math.Max(1, completedSiegeHealth / 100);

				double progressRatio = (double)ResourcesContributed / ResourcesRequired;
				return Math.Max(1, (int)(completedSiegeHealth * progressRatio));
			}
		}

		private static int GetCompletedSiegeHealth(eObjectType siegeType, byte level)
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
				eObjectType.SiegePalintone => Properties.SIEGE_HEALTH_PALINTONE,
				eObjectType.SiegeTrebuchet => Properties.SIEGE_HEALTH_TREBUCHET,
				_ => 10000
			};
		}

		public override bool AddToWorld()
		{
			if (!base.AddToWorld())
				return false;

			Health = MaxHealth;
			return true;
		}

		public override bool Interact(GamePlayer player)
		{
			if (!base.Interact(player))
				return false;

			if (player.Realm != Realm)
				return false;

			Contribute(player);
			return true;
		}

		private void Contribute(GamePlayer player)
		{
			int remaining = ResourcesRequired - ResourcesContributed;
			int fromCarried = SupplyStore.TakeCarried(player, remaining);
			remaining -= fromCarried;

			AbstractGameKeep keep = GetStorageKeep();
			int fromKeep = 0;
			GameSupplyCamp camp = null;
			int fromStores = remaining > 0 && keep != null ? SupplyStore.ConsumeUpTo(keep, player.Realm, remaining, out fromKeep, out camp) : 0;
			int fromCamp = fromStores - fromKeep;
			int contributed = fromCarried + fromStores;

			if (contributed <= 0 && ResourcesContributed < ResourcesRequired)
			{
				player.Out.SendMessage($"=== {GetSiegeName()} Build Site ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				player.Out.SendMessage($"Progress: {ResourcesContributed}/{ResourcesRequired} supplies", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				player.Out.SendMessage(keep != null ? "Neither you nor your realm's stores here have any supplies to contribute!" : "You have no supplies to contribute!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			int oldMaxHealth = MaxHealth;
			ResourcesContributed += contributed;
			Health = Math.Min(Health + MaxHealth - oldMaxHealth, MaxHealth);

			if (fromCarried > 0)
				player.Out.SendMessage($"You contributed {fromCarried} carried supplies to the {GetSiegeName()} build site.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			if (fromKeep > 0)
				player.Out.SendMessage($"You drew {fromKeep} supplies from your realm's stores at {keep.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			if (fromCamp > 0)
				player.Out.SendMessage($"You drew {fromCamp} supplies from {camp.CampName}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			player.Out.SendMessage($"Progress: {ResourcesContributed}/{ResourcesRequired} supplies", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			if (contributed > 0)
			{
				BroadcastToNearby($"{player.Name} contributed {contributed} supplies to the {GetSiegeName()} build site.", player);

				AbstractGameKeep siegeKeep = GameServer.KeepManager.GetClosestKeepToSpot(CurrentRegionID, X, Y, Z, Properties.KEEP_SIEGE_RADIUS);
				SiegeAwardService.RecordSiegeBuild(player, siegeKeep, contributed);
			}

			if (ResourcesContributed >= ResourcesRequired)
				BuildSiege(player);
		}

		private AbstractGameKeep GetStorageKeep()
		{
			// Resource access follows the battle radii around the deployed blueprint,
			// rather than the smaller keep map area. Ownership is checked when consuming.
			AbstractGameKeep keep = GameServer.KeepManager.GetClosestKeepToSpot(
				CurrentRegionID, X, Y, Z, Properties.KEEP_SIEGE_RADIUS);
			if (FrontierResourceStore.IsStorageKeep(keep))
				return keep;

			foreach (GameSupplyCamp camp in SupplyCampService.Instance.GetCampsByRegion(CurrentRegionID))
			{
				if (camp.LinkedKeepID == 0 || GetDistanceTo(camp) > Properties.CAMP_SIEGE_RADIUS)
					continue;

				keep = GameServer.KeepManager.GetKeepByID(camp.LinkedKeepID);
				if (FrontierResourceStore.IsStorageKeep(keep) && keep.Region == CurrentRegionID)
					return keep;
			}

			foreach (GameScoutingPost post in ScoutingPostService.Instance.GetPostsByRegion(CurrentRegionID))
			{
				if (post.LinkedKeepID == 0 || GetDistanceTo(post) > Properties.CAMP_SIEGE_RADIUS)
					continue;

				keep = GameServer.KeepManager.GetKeepByID(post.LinkedKeepID);
				if (FrontierResourceStore.IsStorageKeep(keep) && keep.Region == CurrentRegionID)
					return keep;
			}

			return null;
		}

		private void BuildSiege(GamePlayer player)
		{
			GameSiegeWeapon siege = CreateSiegeWeapon(SiegeType);

			if (siege == null)
			{
				player.Out.SendMessage("Invalid siege blueprint!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			siege.X = X;
			siege.Y = Y;
			siege.Z = Z;
			siege.Heading = Heading;
			siege.CurrentRegion = CurrentRegion;
			siege.Realm = Realm;
			siege.Level = SiegeLevel;
			siege.SuppliesInvested = ResourcesContributed;
			siege.PlacedById = PlacedById;
			siege.PlacedByName = PlacedByName;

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

				case eObjectType.SiegePalintone:
					siege.Name = "field palintone";
					siege.Model = 0xA22;
					break;

				case eObjectType.SiegeTrebuchet:
					siege.Name = "trebuchet";
					siege.Model = 0xA2E;
					break;
			}

			if (!siege.AddToWorld())
			{
				player.Out.SendMessage("The siege weapon could not be deployed here.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			BroadcastToNearby($"{player.Name} constructed a {siege.Name}!", player);
			player.Out.SendMessage($"You constructed a {siege.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			RemoveFromWorld();
			Delete();
		}

		private static GameSiegeWeapon CreateSiegeWeapon(eObjectType siegeType)
		{
			switch (siegeType)
			{
				case eObjectType.SiegeBalista:
					return new GameSiegeBallista();
				case eObjectType.SiegeCatapult:
					return new GameSiegeCatapult();
				case eObjectType.SiegePalintone:
					return new GameSiegePalintone();
				case eObjectType.SiegeRam:
					return new GameSiegeRam();
				case eObjectType.SiegeTrebuchet:
					return new GameSiegeTrebuchet();
				default:
					return null;
			}
		}

		public static int GetResourceCost(eObjectType siegeType, byte level)
		{
			if (siegeType == eObjectType.SiegeRam)
			{
				return level switch
				{
					0 => Properties.SIEGE_RESOURCE_COST_MINI_RAM,
					1 => Properties.SIEGE_RESOURCE_COST_LIGHT_RAM,
					2 => Properties.SIEGE_RESOURCE_COST_MEDIUM_RAM,
					_ => Properties.SIEGE_RESOURCE_COST_HEAVY_RAM
				};
			}

			return siegeType switch
			{
				eObjectType.SiegeBalista => Properties.SIEGE_RESOURCE_COST_BALLISTA,
				eObjectType.SiegeCatapult => Properties.SIEGE_RESOURCE_COST_CATAPULT,
				eObjectType.SiegePalintone => Properties.SIEGE_RESOURCE_COST_PALINTONE,
				eObjectType.SiegeTrebuchet => Properties.SIEGE_RESOURCE_COST_TREBUCHET,
				_ => 0
			};
		}

		private string GetSiegeName()
		{
			return SiegeType switch
			{
				eObjectType.SiegeBalista => "Ballista",
				eObjectType.SiegeCatapult => "Catapult",
				eObjectType.SiegePalintone => "Palintone",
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
					player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
		}

		public override void TakeDamage(GameObject source, eDamageType damageType, int damageAmount, int criticalAmount)
		{
			int oldHealthPercent = HealthPercent;

			base.TakeDamage(source, damageType, damageAmount, criticalAmount);

			if (oldHealthPercent != HealthPercent)
			{
				foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
					ClientService.UpdateObjectForPlayer(player, this);
			}
		}

		public override void Die(GameObject killer)
		{
			string message = $"The {GetSiegeName()} build site has been destroyed!";
			SiegeRecoveryService.OnDestroyed(this, killer);

			foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.INFO_DISTANCE))
				player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);

			RemoveFromWorld();
			Delete();
		}

		public override void StartHealthRegeneration()
		{
		}
	}
}
