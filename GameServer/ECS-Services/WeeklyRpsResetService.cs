using System;
using DOL.Database;
using Blackthorn.GS;

namespace DOL.GS
{
    public sealed class WeeklyRpsResetService : GameServiceBase
    {
        private const string WEEKLY_RPS_KEY = "WEEKLY_RPS";
        private static DateTime lastWeeklyRpsRollover;
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(
           System.Reflection.MethodBase.GetCurrentMethod().DeclaringType
       );

        public static WeeklyRpsResetService Instance { get; }

        static WeeklyRpsResetService()
        {
            Instance = new();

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
                log.Error(Instance.ServiceName + $": Error loading weekly RPS reset intervals: {ex}");
            }
        }

        public override void Tick()
        {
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
                        log.Error(ServiceName + $": Error updating interval: {ex}");
                        // dont reset if interval update fails
                        return;
                    }

                    // update all characters' weekly RPS
                    try
                    {
                        // commit week before the SQL wipes CurrentWeek* columns
                        AchievementGuardService.Instance.CommitWeek();

                        string sql = @"
                                    UPDATE DbCoreCharacter
                                    SET 
                                        LastWeekRps = CurrentWeekRps,
                                        CurrentWeekRps = 0,
                                        LastWeekDeathsPvP = CurrentWeekDeathsPvP,
                                        CurrentWeekDeathsPvP = 0,
                                        CurrentWeekSoloKills = 0
                                    ";
                        GameServer.Database.ExecuteNonQuery(sql);

                        // zero in-memory too, SQL doesn't touch live objects
                        foreach (GamePlayer p in ClientService.Instance.GetPlayers())
                            p.CurrentWeekSoloKills = 0;

                        lastWeeklyRpsRollover = now;
                    }
                    catch (Exception ex)
                    {
                        log.Error(ServiceName + $": Error updating characters: {ex}");
                    }
                }
            }
            catch (Exception ex)
            {
                log.Error(ServiceName + $": Error in WeeklyRpsResetService.Tick: {ex}");
            }
        }
    }
}