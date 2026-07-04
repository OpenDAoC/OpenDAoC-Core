using System;
using DOL.Database;

namespace DOL.GS
{
    public static class QuestRumorSettingsService
    {
        public static bool AreQuestRumorsEnabled(BTPlayer player)
        {
            return player?.AccountSettings?.QuestRumorsDisabled != true;
        }

        public static bool AreQuestRumorsEnabled(string accountName)
        {
            DBAccountSettings settings = GetOrCreateAccountSettings(accountName);
            return settings?.QuestRumorsDisabled != true;
        }

        public static bool TrySetQuestRumorsEnabled(string accountName, bool enabled, out string error)
        {
            error = string.Empty;

            DBAccountSettings settings = GetOrCreateAccountSettings(accountName);
            if (settings == null)
            {
                error = "Account settings not found.";
                return false;
            }

            settings.QuestRumorsDisabled = !enabled;
            settings.Dirty = true;
            GameServer.Database.SaveObject(settings);
            UpdateLivePlayerSettings(settings);
            return true;
        }

        public static bool TrySetQuestRumorsEnabled(BTPlayer player, bool enabled, out string error)
        {
            error = string.Empty;

            if (player?.Client?.Account == null)
            {
                error = "Player account not found.";
                return false;
            }

            DBAccountSettings settings = GetOrCreateAccountSettings(player.Client.Account.Name);
            if (settings == null)
            {
                error = "Account settings not found.";
                return false;
            }

            settings.QuestRumorsDisabled = !enabled;
            settings.Dirty = true;
            GameServer.Database.SaveObject(settings);
            player.AccountSettings = settings;
            return true;
        }

        private static DBAccountSettings GetOrCreateAccountSettings(string accountName)
        {
            string normalizedAccountName = accountName?.Trim();
            if (string.IsNullOrWhiteSpace(normalizedAccountName))
            {
                return null;
            }

            DBAccountSettings settings = GameServer.Database.FindObjectByKey<DBAccountSettings>(normalizedAccountName);
            if (settings != null)
            {
                return settings;
            }

            settings = new DBAccountSettings
            {
                AccountName = normalizedAccountName,
                CreatedAt = DateTime.Now,
                QuestRumorsDisabled = false,
                Dirty = true
            };
            GameServer.Database.AddObject(settings);
            return settings;
        }

        private static void UpdateLivePlayerSettings(DBAccountSettings settings)
        {
            if (settings == null)
            {
                return;
            }

            if (ClientService.Instance.GetClientFromAccountName(settings.AccountName)?.Player is BTPlayer player)
            {
                player.AccountSettings = settings;
            }
        }
    }
}
