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
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(
           System.Reflection.MethodBase.GetCurrentMethod().DeclaringType
       );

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
                log.Error(SERVICE_NAME + ": Error loading monthly RPS reset intervals", ex);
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
                        log.Error(SERVICE_NAME + $": Error updating interval: {ex}");
                        return;
                    }

                    // update all characters' monthly RPS and deaths
                    try
                    {
                        string sql = @"
                                    UPDATE DbCoreCharacter
                                    SET 
                                        LastMonthRps = CurrentMonthRps,
                                        CurrentMonthRps = 0,
                                        LastMonthDeathsPvP = CurrentMonthDeathsPvP,
                                        CurrentMonthDeathsPvP = 0
                                    ";
                        GameServer.Database.ExecuteNonQuery(sql);
                        lastMonthlyRpsRollover = now;
                    }
                    catch (Exception ex)
                    {
                        log.Error(SERVICE_NAME + $": Error updating characters: {ex}");
                    }
                }
            }
            catch (Exception ex)
            {
                log.Error(SERVICE_NAME + $": Error in MonthlyRpsResetService.Tick: {ex}");
            }

            Diagnostics.StopPerfCounter(SERVICE_NAME);
        }
    }
}