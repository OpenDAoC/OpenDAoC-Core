using System;
using DOL.Database;
using DOL.GS.Keeps;

namespace DOL.GS
{
    public enum KillSpamMode
    {
        Global = 0,
        Pvp = 1,
        Zone = 2,
        Off = 3
    }

    public static class KillSpamSettingsService
    {
        public static KillSpamMode Normalize(int mode) => mode >= 0 && mode <= 3 ? (KillSpamMode)mode : KillSpamMode.Global;

        public static string Name(KillSpamMode mode) => Normalize((int)mode).ToString().ToLowerInvariant();

        public static bool TryParse(string value, out KillSpamMode mode)
        {
            mode = KillSpamMode.Global;
            switch (value?.Trim().ToLowerInvariant())
            {
                case "global": return true;
                case "pvp": mode = KillSpamMode.Pvp; return true;
                case "zone": mode = KillSpamMode.Zone; return true;
                case "off": mode = KillSpamMode.Off; return true;
                default: return false;
            }
        }

        public static bool ShouldReceive(KillSpamMode mode, bool inPvpZone, bool sameZone)
        {
            switch (Normalize((int)mode))
            {
                case KillSpamMode.Off: return false;
                case KillSpamMode.Zone: return sameZone;
                case KillSpamMode.Pvp: return inPvpZone;
                default: return true;
            }
        }

        public static bool ShouldReceive(GamePlayer recipient, GamePlayer victim)
        {
            return recipient == victim || ShouldReceive(
                recipient is BTPlayer player ? player.KillSpamMode : KillSpamMode.Global,
                recipient.CurrentZone?.IsRvR == true, recipient.CurrentZone == victim.CurrentZone);
        }

        public static bool IsFrontierKill(GamePlayer victim, GameObject killer)
        {
            if (victim?.CurrentZone == null || !victim.CurrentZone.IsRvR || victim.CurrentZone.IsBG
                || killer == null || killer == victim || killer.Realm == eRealm.None || killer.Realm == victim.Realm)
                return false;

            return killer is GamePlayer || killer is GameKeepGuard
                || (killer is GameNPC npc && npc.Brain is DOL.AI.Brain.IControlledBrain brain && brain.GetPlayerOwner() != null);
        }

        // These methods are only used by the command/API. Broadcasts read BTPlayer's cached field.
        public static KillSpamMode GetMode(string accountName) => Normalize(GetSettings(accountName)?.KillSpamMode ?? 0);

        public static bool TrySetMode(string accountName, KillSpamMode mode, out string error)
        {
            error = string.Empty;
            if ((int)mode < 0 || (int)mode > 3)
            {
                error = "Choose global, pvp, zone, or off.";
                return false;
            }

            DBAccountSettings settings = GetSettings(accountName);
            if (settings == null)
            {
                error = "Account settings not found.";
                return false;
            }

            int previous = settings.KillSpamMode;
            settings.KillSpamMode = (int)mode;
            bool saved = settings.IsPersisted ? GameServer.Database.SaveObject(settings) : GameServer.Database.AddObject(settings);
            if (!saved)
            {
                settings.KillSpamMode = previous;
                error = "Could not save kill spam setting. Please try again.";
                return false;
            }

            if (ClientService.Instance.GetClientFromAccountName(settings.AccountName)?.Player is BTPlayer player)
                player.AccountSettings = settings;

            return true;
        }

        private static DBAccountSettings GetSettings(string accountName)
        {
            if (string.IsNullOrWhiteSpace(accountName)) return null;
            accountName = accountName.Trim();
            if (ClientService.Instance.GetClientFromAccountName(accountName)?.Player is BTPlayer player)
                return player.AccountSettings;

            return GameServer.Database.FindObjectByKey<DBAccountSettings>(accountName)
                ?? new DBAccountSettings { AccountName = accountName, CreatedAt = DateTime.Now };
        }
    }
}
