using System;
using System.Collections.Generic;
using DOL.Database;
using ECS.Debug;
using log4net;

namespace DOL.GS
{
    public static class WeeklyRpsResetService
    {
        private const string SERVICE_NAME = "WeeklyRpsResetService";
        private const string WEEKLY_RPS_KEY = "WEEKLY_RPS";
        private static DateTime lastWeeklyRpsRollover;

        static WeeklyRpsResetService()
        {
            try
            {
                var intervals = GameServer.Database.SelectAllObjects<DbTaskRefreshInterval>();
                foreach (var interval in intervals)
                {
                    if (interval.RolloverInterval.Equals(WEEKLY_RPS_KEY, StringComparison.OrdinalIgnoreCase))
                        lastWeeklyRpsRollover = DateTime.SpecifyKind(interval.LastRollover, DateTimeKind.Utc);
                }
            }
            catch (Exception ex)
            {
                LogManager.GetLogger(SERVICE_NAME).Error($"Error loading weekly RPS reset intervals: {ex}");
            }
        }

        public static void Tick()
        {
            GameLoop.CurrentServiceTick = SERVICE_NAME;
            Diagnostics.StartPerfCounter(SERVICE_NAME);

            try
            {
                DateTime now = DateTime.UtcNow;
                int daysSinceMonday = ((int)now.DayOfWeek - (int)DayOfWeek.Monday + 7) % 7;
                DateTime thisMonday6 = now.Date.AddDays(-daysSinceMonday).AddHours(6);

                if (lastWeeklyRpsRollover < thisMonday6 && now >= thisMonday6)
                {
                    // update interval
                    try
                    {
                        var interval = GameServer.Database.SelectObject<DbTaskRefreshInterval>(
                            DB.Column("RolloverInterval").IsEqualTo(WEEKLY_RPS_KEY));

                        if (interval != null)
                        {
                            interval.LastRollover = now;
                            GameServer.Database.SaveObject(interval);
                        }
                        else
                        {
                            var newInterval = new DbTaskRefreshInterval
                            {
                                LastRollover = now,
                                RolloverInterval = WEEKLY_RPS_KEY
                            };
                            GameServer.Database.AddObject(newInterval);
                        }
                    }
                    catch (Exception ex)
                    {
                        LogManager.GetLogger(SERVICE_NAME).Error($"Error updating interval: {ex}");
                        // dont reset if interval update fails
                        return;
                    }

                    // update all characters' weekly RPS
                    try
                    {
                        var characters = GameServer.Database.SelectAllObjects<DbCoreCharacter>();
                        foreach (var character in characters)
                        {
                            character.LastWeekRps = character.CurrentWeekRps;
                            character.CurrentWeekRps = 0;

                            character.LastWeekDeathsPvP = character.CurrentWeekDeathsPvP;
                            character.CurrentWeekDeathsPvP = 0;

                            GameServer.Database.SaveObject(character);
                        }
                        lastWeeklyRpsRollover = now;
                    }
                    catch (Exception ex)
                    {
                        LogManager.GetLogger(SERVICE_NAME).Error($"Error updating characters: {ex}");
                    }
                }
            }
            catch (Exception ex)
            {
                LogManager.GetLogger(SERVICE_NAME).Error($"Error in WeeklyRpsResetService.Tick: {ex}");
            }

            Diagnostics.StopPerfCounter(SERVICE_NAME);
        }
    }
}