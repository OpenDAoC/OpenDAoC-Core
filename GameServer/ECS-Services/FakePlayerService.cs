using System.Collections.Generic;
using System.Threading.Tasks;
using DOL.Events;
using DOL.GS.Commands;

namespace DOL.GS
{
    public sealed class FakePlayerService : GameServiceBase
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static List<FakePlayer> FakePlayers = new();

        private static long lastTick = 0;
        private const long TICK_INTERVAL = 1000; // 1s

        public static FakePlayerService Instance { get; }

        static FakePlayerService()
        {
            Instance = new();
        }

        public override void Tick()
        {
            if (lastTick + TICK_INTERVAL <= GameLoop.GameLoopTime)
            {
                 
                Parallel.ForEach(FakePlayers, fakePlayer =>
                {
                    // Bots are driven by BotService; this loop's free mana and auto-revive would cheat for them.
                    if (fakePlayer is Bots.BotPlayer)
                        return;

                    using (var measure = BTUtils.MeasurePerformance($"FakePlayerTick_{fakePlayer.Name}", 10))
                    {
                        if (!fakePlayer.IsAlive)
                        {
                            long deathTime = fakePlayer.TempProperties.GetProperty<long>("DEAD_TIME");
                            if (GameLoop.GameLoopTime - deathTime > 10000)
                            {

                                fakePlayer.Health = fakePlayer.MaxHealth;
                                fakePlayer.Mana = fakePlayer.MaxMana;
                                fakePlayer.Endurance = fakePlayer.MaxEndurance;
                                measure.Start("UpdateFake");
                                fakePlayer.UpdateFake();
                                measure.End("UpdateFake");
                                measure.Start("OnRez");
                                fakePlayer.OnRez(measure);
                                measure.End("OnRez");
                                measure.Start("Functions2");
                                fakePlayer.StopReleaseTimer();
                                fakePlayer.Notify(GamePlayerEvent.Revive, fakePlayer);
                                measure.End("Functions2");
                            }
                        }
                                
                        measure.Start("UpdateFake");
                        fakePlayer.UpdateFake();
                        measure.End("UpdateFake");

                        // Legacy quest bots use the same one-second service cadence as the other
                        // fake players. Their manager keeps its original three-second interval,
                        // without one repeating Timer object per bot.
                        if (fakePlayer is BotFakePlayer bot)
                            bot.TickQuestAutomation();
                    }
                });
                
                lastTick = GameLoop.GameLoopTime;
            }
        }
    }
}
