using System;
using System.Collections.Generic;
using DOL.Database;
using ECS.Debug;
using log4net;

namespace DOL.GS
{
    public static class MonthlyRpsResetService
    {
        private const string SERVICE_NAME = "MonthlyRpsResetService";
        private const string Monthly_RPS_KEY = "MONTHLY_RPS";
        private static DateTime lastMonthlyRpsRollover;

        static MonthlyRpsResetService()
        {
            try
            {
                var intervals = GameServer.Database.SelectAllObjects<DbTaskRefreshInterval>();
                foreach (var interval in intervals)
                {
                    if (interval.RolloverInterval.Equals(Monthly_RPS_KEY, StringComparison.OrdinalIgnoreCase))
                        lastMonthlyRpsRollover = DateTime.SpecifyKind(interval.LastRollover, DateTimeKind.Utc);
                }
            }
            catch (Exception ex)
            {
                LogManager.GetLogger(SERVICE_NAME).Error($"Error loading monthly RPS reset intervals: {ex}");
            }
        }

        public static void Tick()
        {
            GameLoop.CurrentServiceTick = SERVICE_NAME;
            Diagnostics.StartPerfCounter(SERVICE_NAME);

            try
            {
                DateTime now = DateTime.UtcNow;
                DateTime firstOfMonth = new DateTime(now.Year, now.Month, 1, 6, 0, 0, DateTimeKind.Utc);

                if (lastMonthlyRpsRollover < firstOfMonth && now >= firstOfMonth)
                {
                    // update interval
                    try
                    {
                        var interval = GameServer.Database.SelectObject<DbTaskRefreshInterval>(
                            DB.Column("RolloverInterval").IsEqualTo(Monthly_RPS_KEY));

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
                                RolloverInterval = Monthly_RPS_KEY
                            };
                            GameServer.Database.AddObject(newInterval);
                        }
                    }
                    catch (Exception ex)
                    {
                        LogManager.GetLogger(SERVICE_NAME).Error($"Error updating interval: {ex}");
                        return;
                    }

                    // update all characters' monthly RPS and deaths
                    try
                    {
                        var characters = GameServer.Database.SelectAllObjects<DbCoreCharacter>();
                        foreach (var character in characters)
                        {
                            character.LastMonthRps = character.CurrentMonthRps;
                            character.CurrentMonthRps = 0;

                            character.LastMonthDeathsPvP = character.CurrentMonthDeathsPvP;
                            character.CurrentMonthDeathsPvP = 0;

                            GameServer.Database.SaveObject(character);
                        }
                        lastMonthlyRpsRollover = now;
                    }
                    catch (Exception ex)
                    {
                        LogManager.GetLogger(SERVICE_NAME).Error($"Error updating characters: {ex}");
                    }
                }
            }
            catch (Exception ex)
            {
                LogManager.GetLogger(SERVICE_NAME).Error($"Error in MonthlyRpsResetService.Tick: {ex}");
            }

            Diagnostics.StopPerfCounter(SERVICE_NAME);
        }
    }
}