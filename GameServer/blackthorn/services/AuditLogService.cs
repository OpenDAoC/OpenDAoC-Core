using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using DOL.Database;
using DOL.Events;
using DOL.GS.Housing;
using DOL.Logging;
using Newtonsoft.Json;

namespace DOL.GS.Services
{
	public static class AuditLogService
	{
		public const string ItemEnhanced = "ItemEnhanced";
		public const string LootChestOpened = "LootChestOpened";
		public const string HighUtilityItemSoldToMerchant = "HighUtilityItemSoldToMerchant";
		public const string HighUtilityItemDestroyed = "HighUtilityItemDestroyed";
		public const string PlayerTradeCompleted = "PlayerTradeCompleted";
		public const string MarketItemListed = "MarketItemListed";
		public const string MarketItemUnlisted = "MarketItemUnlisted";
		public const string MarketItemBought = "MarketItemBought";
		public const string HousingItemBought = "HousingItemBought";
		public const string HouseLotPurchased = "HouseLotPurchased";
		public const string HouseBuilt = "HouseBuilt";
		public const string HouseUpgraded = "HouseUpgraded";
		public const string HouseLost = "HouseLost";
		public const string HouseTransferredToGuild = "HouseTransferredToGuild";
		public const string HouseRentDeposited = "HouseRentDeposited";
		public const string HouseRentPaid = "HouseRentPaid";
		public const string HouseAppearanceChanged = "HouseAppearanceChanged";
		public const string HousePermissionChanged = "HousePermissionChanged";
		public const string HouseDecorationPlaced = "HouseDecorationPlaced";
		public const string HouseDecorationRemoved = "HouseDecorationRemoved";
		public const string HousePorchChanged = "HousePorchChanged";
		public const string HouseConsignmentChanged = "HouseConsignmentChanged";
		public const string HouseConsignmentItemListed = "HouseConsignmentItemListed";
		public const string HouseConsignmentItemUnlisted = "HouseConsignmentItemUnlisted";
		public const string HouseConsignmentItemBought = "HouseConsignmentItemBought";
		public const string HouseConsignmentPriceChanged = "HouseConsignmentPriceChanged";
		public const string HouseVaultItemDeposited = "HouseVaultItemDeposited";
		public const string HouseVaultItemWithdrawn = "HouseVaultItemWithdrawn";
		public const string VaultItemWithdrawn = "VaultItemWithdrawn";
		public const string ConsignmentMerchantMoneyWithdrawn = "ConsignmentMerchantMoneyWithdrawn";
		public const string MarketMailClaimed = "MarketMailClaimed";
		public const string HighUtilityItemSalvaged = "HighUtilityItemSalvaged";
		public const string LootRollResolved = "LootRollResolved";
		public const string KeepReforgeItemPlaced = "KeepReforgeItemPlaced";
		public const string KeepReforgeResourcesGathered = "KeepReforgeResourcesGathered";
		public const string KeepReforgeResourcesTurnedIn = "KeepReforgeResourcesTurnedIn";
		public const string KeepReforgeResourcesDeposited = "KeepReforgeResourcesDeposited";
		public const string KeepReforgeItemClaimed = "KeepReforgeItemClaimed";
		public const string KeepReforgeAppearanceDeposited = "KeepReforgeAppearanceDeposited";
		public const string KeepReforgeAppearanceApplied = "KeepReforgeAppearanceApplied";
		public const string DarknessFallsSealConverted = "DarknessFallsSealConverted";
		public const string PatternUsedViaApi = "PatternUsedViaApi";
		public const string TimeTrialEntered = "TimeTrialEntered";
		public const string TimeTrialLeft = "TimeTrialLeft";
		public const string ItemPrimedForExtraction = "ItemPrimedForExtraction";
		public const string PatternExtractedFromItem = "PatternExtractedFromItem";
		public const string ItemAppearanceRestored = "ItemAppearanceRestored";
		public const string KilledNamed = "KilledNamed";
		public const string QuestExperienceRewarded = "QuestExperienceRewarded";
		public const string PlayerProgression = "player_progression";
		public const string RvrLowResourceMana = "rvr_low_resource_mana";
		public const string RvrLowResourceEndurance = "rvr_low_resource_endurance";

		public const double HighUtilityThreshold = 50;

		private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
		private static readonly ConcurrentQueue<AuditLogEntry> _pendingEntries = new();

		private const int FlushIntervalMs = 60000;
		private const int MaxBatchSize = 250;

		private static Timer _flushTimer;
		private static int _isFlushing;

		public static bool Init()
		{
			if (_flushTimer != null)
				return true;

			_flushTimer = new Timer(FlushPendingEntries, null, FlushIntervalMs, FlushIntervalMs);
			log.Info("AuditLogService initialized");
			return true;
		}

		public static void Shutdown()
		{
			Timer timer = Interlocked.Exchange(ref _flushTimer, null);
			timer?.Change(Timeout.Infinite, Timeout.Infinite);
			timer?.Dispose();

			FlushPendingEntries();
		}

		public static void Record(GamePlayer owner, string type, object details)
		{
			if (owner == null)
				return;

			Record(GetPlayerId(owner), owner.Name, type, details);
		}

		public static void Record(string ownerID, string ownerName, string type, object details)
		{
			if (string.IsNullOrWhiteSpace(type))
				return;

			string serializedDetails;
			try
			{
				serializedDetails = JsonConvert.SerializeObject(details ?? new { });
			}
			catch (Exception ex)
			{
				log.Warn($"Failed to serialize audit details for {type}.", ex);
				serializedDetails = "{}";
			}

			_pendingEntries.Enqueue(new AuditLogEntry
			{
				Date = DateTime.Now,
				OwnerID = ownerID ?? string.Empty,
				OwnerName = ownerName ?? string.Empty,
				Type = type,
				Details = serializedDetails
			});
		}

		public static string GetPlayerId(GamePlayer player)
		{
			if (player == null)
				return string.Empty;

			if (!string.IsNullOrWhiteSpace(player.DBCharacter?.ObjectId))
				return player.DBCharacter.ObjectId;

			if (!string.IsNullOrWhiteSpace(player.ObjectId))
				return player.ObjectId;

			return player.InternalID ?? string.Empty;
		}

		public static double GetUtility(DbItemTemplate item)
		{
			if (item == null)
				return 0;

			if (item.Utility > 0)
				return item.Utility;

			try
			{
				return ItemUtilityCalculator.GetTotalUtility(item);
			}
			catch
			{
				return 0;
			}
		}

		public static double GetUtility(DbInventoryItem item)
		{
			if (item == null)
				return 0;

			if (item.Utility > 0)
				return item.Utility;

			try
			{
				return new GameInventoryItem(item).GetTotalUtility();
			}
			catch
			{
				return 0;
			}
		}

		public static bool IsHighUtility(DbItemTemplate item)
		{
			return GetUtility(item) >= HighUtilityThreshold;
		}

		public static bool IsHighUtility(DbInventoryItem item)
		{
			return GetUtility(item) >= HighUtilityThreshold;
		}

		public static object SnapshotPlayer(GamePlayer player)
		{
			if (player == null)
				return null;

			return new
			{
				id = GetPlayerId(player),
				name = player.Name,
				accountName = player.Client?.Account?.Name,
				realm = player.Realm.ToString(),
				level = player.Level
			};
		}

		public static object SnapshotPlayerProgression(GamePlayer player)
		{
			if (player == null)
				return null;

			return new
			{
				level = player.Level,
				totalExp = player.Experience,
				totalRealmPoints = player.RealmPoints,
				mithril = player.Mithril,
				platinum = player.Platinum,
				gold = player.Gold,
				silver = player.Silver,
				copper = player.Copper,
				zoneId = player.CurrentZone?.ID ?? 0,
				x = player.X,
				y = player.Y,
				z = player.Z
			};
		}

		public static object SnapshotHouse(House house)
		{
			return house == null ? null : SnapshotHouse(house.DatabaseItem);
		}

		public static object SnapshotHouse(DbHouse house)
		{
			if (house == null)
				return null;

			return new
			{
				houseNumber = house.HouseNumber,
				regionId = house.RegionID,
				x = house.X,
				y = house.Y,
				z = house.Z,
				heading = house.Heading,
				ownerId = house.OwnerID,
				ownerName = house.Name,
				model = house.Model,
				guildHouse = house.GuildHouse,
				guildName = house.GuildName,
				porch = house.Porch,
				hasConsignment = house.HasConsignment,
				keptMoney = house.KeptMoney,
				lastPaid = house.LastPaid,
				noPurge = house.NoPurge
			};
		}

		public static object SnapshotHousePermission(DbHousePermissions permission)
		{
			if (permission == null)
				return null;

			return new
			{
				permissionLevel = permission.PermissionLevel,
				canEnterHouse = permission.CanEnterHouse,
				vault1 = permission.Vault1,
				vault2 = permission.Vault2,
				vault3 = permission.Vault3,
				vault4 = permission.Vault4,
				canChangeExternalAppearance = permission.CanChangeExternalAppearance,
				changeInterior = permission.ChangeInterior,
				changeGarden = permission.ChangeGarden,
				canBanish = permission.CanBanish,
				canUseMerchants = permission.CanUseMerchants,
				canUseTools = permission.CanUseTools,
				canBindInHouse = permission.CanBindInHouse,
				consignmentMerchant = permission.ConsignmentMerchant,
				canPayRent = permission.CanPayRent
			};
		}

		public static object SnapshotItem(DbItemTemplate item)
		{
			if (item == null)
				return null;

			return new
			{
				objectId = item.ObjectId,
				id_nb = item.Id_nb,
				name = item.Name,
				count = 1,
				utility = GetUtility(item),
				level = item.Level,
				quality = item.Quality,
				slotPosition = (int?)null,
				ownerId = (string)null,
				sellPrice = item.Price,
				packageId = item.PackageID,
				isCrafted = (bool?)null
			};
		}

		public static object SnapshotItem(DbInventoryItem item)
		{
			if (item == null)
				return null;

			return new
			{
				objectId = item.ObjectId,
				id_nb = item.Id_nb,
				name = item.Name,
				count = item.Count,
				utility = GetUtility(item),
				level = item.Level,
				quality = item.Quality,
				slotPosition = item.SlotPosition,
				ownerId = item.OwnerID,
				sellPrice = item.SellPrice > 0 ? item.SellPrice : item.Price,
				packageId = item.PackageID,
				isCrafted = item.IsCrafted
			};
		}

		public static object SnapshotItems(IEnumerable<DbInventoryItem> items)
		{
			return (items ?? Enumerable.Empty<DbInventoryItem>())
				.Select(item => SnapshotItem(item))
				.ToList();
		}

		private static void FlushPendingEntries(object _ = null)
		{
			if (_pendingEntries.IsEmpty || Interlocked.Exchange(ref _isFlushing, 1) == 1)
				return;

			List<DbAuditLog> records = new();

			try
			{
				while (records.Count < MaxBatchSize && _pendingEntries.TryDequeue(out AuditLogEntry entry))
				{
					records.Add(new DbAuditLog
					{
						Date = entry.Date,
						OwnerID = entry.OwnerID,
						OwnerName = entry.OwnerName,
						Type = entry.Type,
						Details = entry.Details
					});
				}

				if (records.Count == 0)
					return;

				if (!GameServer.Database.AddObject(records))
				{
					log.Warn($"Batch insert returned false for {records.Count} audit log records.");
					Requeue(records);
				}
			}
			catch (Exception ex)
			{
				log.Error($"Failed to batch insert {records.Count} audit log records.", ex);
				Requeue(records);
			}
			finally
			{
				Interlocked.Exchange(ref _isFlushing, 0);
			}
		}

		private static void Requeue(IEnumerable<DbAuditLog> records)
		{
			foreach (DbAuditLog record in records)
			{
				_pendingEntries.Enqueue(new AuditLogEntry
				{
					Date = record.Date,
					OwnerID = record.OwnerID,
					OwnerName = record.OwnerName,
					Type = record.Type,
					Details = record.Details
				});
			}
		}

		[GameServerStoppedEvent]
		public static void OnServerStopped(DOLEvent e, object sender, EventArgs args)
		{
			Shutdown();
		}

		private struct AuditLogEntry
		{
			public DateTime Date;
			public string OwnerID;
			public string OwnerName;
			public string Type;
			public string Details;
		}
	}
}
