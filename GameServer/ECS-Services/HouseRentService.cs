using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using DOL.Database;
using DOL.GS.Housing;
using DOL.GS.ServerProperties;
using DOL.GS.Services;
using DOL.Logging;
using static DOL.GS.RolloverSchedulerService;

namespace DOL.GS
{
    public static class HouseRentService
    {
        public static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public static void Initialize()
        {
            // We check every hour; rent collection only runs after the individual
            // RENT_DUE_DAYS timer expires, while Discord reminders run beforehand.
            RolloverSchedulerService.Instance.Subscribe(IntervalKey.Hourly, CheckRents);
        }

        private static readonly Queue<House> _removalQueue = new(); // Populated by ProcessHouseRent.
        private static readonly Lock _removalLock = new();
        private static readonly Dictionary<string, DateTime> _discordRentReminders = new(StringComparer.Ordinal);
        private static readonly Lock _discordRentReminderLock = new();

        private static void CheckRents()
        {
            if (Properties.RENT_DUE_DAYS <= 0)
                return;

            List<House> houses = HouseMgr.GetHouses();

            if (houses.Count == 0)
                return;

            CleanupDiscordRentReminders(DateTime.Now);
            GameLoop.ExecuteForEach(houses, houses.Count, ProcessHouseRent);

            while (_removalQueue.TryDequeue(out House house))
                HouseMgr.RemoveHouse(house, null, "rent_repossession");
        }

        private static void ProcessHouseRent(House house)
        {
            try
            {
                if (string.IsNullOrEmpty(house.OwnerID) || house.NoPurge)
                    return;

                long rent = HouseMgr.GetRentByModel(house.Model);

                if (rent <= 0)
                    return;

                DateTime now = DateTime.Now;
                TimeSpan diff = now - house.LastPaid;
                TimeSpan timeUntilRentDue = house.LastPaid.AddDays(Properties.RENT_DUE_DAYS) - now;

                long lockboxAmount = house.KeptMoney;
                GameConsignmentMerchant consignmentMerchant = house.ConsignmentMerchant;
                long consignmentAmount = consignmentMerchant?.TotalMoney ?? 0;

                if (timeUntilRentDue > TimeSpan.Zero &&
                    timeUntilRentDue <= TimeSpan.FromDays(Properties.RENT_DUE_DAYS) &&
                    !CanCoverRent(lockboxAmount, consignmentAmount, rent))
                {
                    SendDiscordRentReminders(house, timeUntilRentDue);
                }

                if (diff.Days < Properties.RENT_DUE_DAYS)
                    return;

                // Try to pull from the lockbox first.
                if (lockboxAmount >= rent)
                {
                    house.KeptMoney -= rent;
                    house.LastPaid = now;
                    house.SaveIntoDatabase();

                    AuditLogService.Record(house.OwnerID, house.Name, AuditLogService.HouseRentPaid, new
                    {
                        house = AuditLogService.SnapshotHouse(house),
                        amount = rent,
                        source = "lockbox"
                    });
                    return;
                }

                // Try to pull from the consignment merchant.
                if (consignmentMerchant != null)
                {
                    consignmentAmount = consignmentMerchant.TotalMoney;
                    long remainingDifference = rent - lockboxAmount;

                    if (remainingDifference <= consignmentAmount)
                    {
                        // TotalMoney delegates to ConsignmentState and immediately saves the consignment merchant.
                        house.KeptMoney = 0;
                        consignmentMerchant.TotalMoney -= remainingDifference;
                        house.LastPaid = now;
                        house.SaveIntoDatabase();

                        AuditLogService.Record(house.OwnerID, house.Name, AuditLogService.HouseRentPaid, new
                        {
                            house = AuditLogService.SnapshotHouse(house),
                            amount = rent,
                            lockboxAmount,
                            consignmentAmount,
                            source = "lockbox_and_consignment"
                        });
                        return;
                    }
                }

                // If we reached here, they can't afford rent.
                if (log.IsWarnEnabled)
                    log.Warn($"House {house.HouseNumber} owned by {house.Name} can't afford rent and is being repossessed! rentAmount: {rent} lockboxAmount: {lockboxAmount} consignmentAmount: {consignmentAmount}");

                lock (_removalLock)
                {
                    _removalQueue.Enqueue(house);
                }
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error($"{nameof(ProcessHouseRent)} failed (House: {house.HouseNumber})", e);
            }
        }

        private static bool CanCoverRent(long lockboxAmount, long consignmentAmount, long rent)
        {
            return lockboxAmount >= rent ||
                (lockboxAmount < rent && consignmentAmount >= rent - lockboxAmount);
        }

        private static void CleanupDiscordRentReminders(DateTime now)
        {
            DateTime cutoff = now.AddDays(-Math.Max(1, Properties.RENT_DUE_DAYS));
            lock (_discordRentReminderLock)
            {
                List<string> expiredKeys = null;
                foreach (KeyValuePair<string, DateTime> reminder in _discordRentReminders)
                {
                    if (reminder.Value < cutoff)
                        (expiredKeys ??= new List<string>()).Add(reminder.Key);
                }

                if (expiredKeys == null)
                    return;

                foreach (string key in expiredKeys)
                    _discordRentReminders.Remove(key);
            }
        }

        private static void SendDiscordRentReminders(House house, TimeSpan timeUntilRentDue)
        {
            if (!DiscordRuntimeSettings.NotificationsEnabled || !DiscordNotificationBotService.IsInitialized)
                return;

            string areaName = GetHouseAreaName(house);
            if (house.DatabaseItem.GuildHouse)
            {
                SendGuildHouseRentReminders(house, areaName, timeUntilRentDue);
                return;
            }

            DbCoreCharacter owner = GameServer.Database.FindObjectByKey<DbCoreCharacter>(house.OwnerID);
            if (owner == null || string.IsNullOrEmpty(owner.AccountName))
                return;

            DBAccountSettings settings = GameServer.Database.FindObjectByKey<DBAccountSettings>(owner.AccountName);
            if (settings == null || string.IsNullOrWhiteSpace(settings.DiscordID))
                return;

            QueueDiscordRentReminder(
                settings.DiscordID,
                false,
                house,
                areaName,
                timeUntilRentDue);
        }

        private static void SendGuildHouseRentReminders(
            House house,
            string areaName,
            TimeSpan timeUntilRentDue)
        {
            Guild guild = GuildMgr.GetGuildByGuildID(house.OwnerID);
            if (guild == null)
                return;

            IList<DbCoreCharacter> members = GameServer.Database.SelectObjects<DbCoreCharacter>(
                DB.Column(nameof(DbCoreCharacter.GuildID)).IsEqualTo(house.OwnerID));
            if (members.Count == 0)
                return;

            HashSet<string> accountNames = new(StringComparer.OrdinalIgnoreCase);
            foreach (DbCoreCharacter member in members)
            {
                if (!string.IsNullOrEmpty(member?.AccountName))
                    accountNames.Add(member.AccountName);
            }

            if (accountNames.Count == 0)
                return;

            IList<DBAccountSettings> linkedSettings = GameServer.Database.SelectObjects<DBAccountSettings>(
                DB.Column(nameof(DBAccountSettings.AccountName)).IsIn(accountNames));
            if (linkedSettings.Count == 0)
                return;

            Dictionary<string, string> discordIdsByAccount = new(StringComparer.OrdinalIgnoreCase);
            foreach (DBAccountSettings settings in linkedSettings)
            {
                if (settings != null &&
                    !string.IsNullOrEmpty(settings.AccountName) &&
                    !string.IsNullOrWhiteSpace(settings.DiscordID))
                    discordIdsByAccount[settings.AccountName] = settings.DiscordID;
            }

            HashSet<string> sentToDiscordIds = new(StringComparer.Ordinal);
            foreach (DbCoreCharacter member in members)
            {
                if (member == null ||
                    !discordIdsByAccount.TryGetValue(member.AccountName, out string discordId) ||
                    !house.CanPayRentForGuildMember(
                        member.AccountName,
                        member.Name,
                        guild,
                        guild.GetRankByID(member.GuildRank)) ||
                    !sentToDiscordIds.Add(discordId))
                    continue;

                QueueDiscordRentReminder(
                    discordId,
                    true,
                    house,
                    areaName,
                    timeUntilRentDue);
            }
        }

        private static void QueueDiscordRentReminder(
            string discordId,
            bool guildHouse,
            House house,
            string areaName,
            TimeSpan timeUntilRentDue)
        {
            string key = $"{house.HouseNumber}:{(guildHouse ? 'g' : 'p')}:{discordId}";
            lock (_discordRentReminderLock)
            {
                if (_discordRentReminders.TryGetValue(key, out DateTime lastPaid) &&
                    lastPaid == house.LastPaid)
                    return;

                if (!DiscordNotificationBotService.TrySendHouseRentReminder(
                    discordId,
                    guildHouse,
                    house.HouseNumber,
                    house.Realm,
                    areaName,
                    timeUntilRentDue))
                    return;

                _discordRentReminders[key] = house.LastPaid;
            }
        }

        private static string GetHouseAreaName(House house)
        {
            Region region = WorldMgr.GetRegion(house.RegionID);
            Zone zone = region?.GetZone(house.X, house.Y);
            return zone?.Description ?? region?.Description ?? "Unknown area";
        }
    }
}
