namespace DOL.GS.Services
{
    public static class RvrResourceDepletionTracker
    {
        public const int LowThresholdPercent = 10;
        public const int RecoveryThresholdPercent = 25;

        public static bool ShouldRecord(ref bool episodeActive, int current, int maximum, bool isRvR)
        {
            if (!isRvR || maximum <= 0)
            {
                episodeActive = false;
                return false;
            }

            long scaledCurrent = (long)current * 100;

            if (episodeActive)
            {
                if (scaledCurrent >= (long)maximum * RecoveryThresholdPercent)
                    episodeActive = false;

                return false;
            }

            if (scaledCurrent >= (long)maximum * LowThresholdPercent)
                return false;

            episodeActive = true;
            return true;
        }

        public static void RecordMana(GamePlayer player, int current, int maximum)
        {
            Record(player, AuditLogService.RvrLowResourceMana, current, maximum);
        }

        public static void RecordEndurance(GamePlayer player, int current, int maximum)
        {
            Record(player, AuditLogService.RvrLowResourceEndurance, current, maximum);
        }

        private static void Record(GamePlayer player, string auditType, int current, int maximum)
        {
            AuditLogService.Record(player, auditType, new
            {
                current,
                maximum,
                percent = maximum > 0 ? current * 100.0 / maximum : 0,
                classId = player.CharacterClass?.ID ?? 0,
                className = player.CharacterClass?.Name ?? "Unknown",
                realm = player.Realm.ToString(),
                level = player.Level,
                groupSize = player.Group?.MemberCount ?? 1,
                inCombat = player.InCombat,
                regionId = player.CurrentRegionID,
                zoneId = player.CurrentZone?.ID ?? 0
            });
        }
    }
}
