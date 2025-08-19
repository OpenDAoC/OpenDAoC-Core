using System;
using DOL.Database;

namespace DOL.GS
{
    public sealed class MonthlyRpsResetService : GameServiceBase
    {
        private const string Monthly_RPS_KEY = "MONTHLY_RPS";
        private static DateTime lastMonthlyRpsRollover;
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(
           System.Reflection.MethodBase.GetCurrentMethod().DeclaringType
       );

        public static MonthlyRpsResetService Instance { get; }

        static MonthlyRpsResetService()
        {
            Instance = new();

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
                log.Error(Instance.ServiceName + ": Error loading monthly RPS reset intervals", ex);
            }
        }

        public override void Tick()
        {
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
                        log.Error(ServiceName + $": Error updating interval: {ex}");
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
                        log.Error(ServiceName + $": Error updating characters: {ex}");
                    }
                }
            }
            catch (Exception ex)
            {
                log.Error(ServiceName + $": Error in MonthlyRpsResetService.Tick: {ex}");
            }
        }
    }
}