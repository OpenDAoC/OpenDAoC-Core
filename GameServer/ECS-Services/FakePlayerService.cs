using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DOL.Events;
using DOL.GS.Commands;

namespace DOL.GS
{
    public sealed class FakePlayerService : GameServiceBase
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        // Keep the public registry for the existing fake-player commands and
        // services. Autonomous BotPlayer instances are tracked separately for
        // the one-second legacy fake-player tick: BotService already drives
        // those bots, so scanning and partitioning them here is wasted work.
        public static List<FakePlayer> FakePlayers = new();
        private static readonly List<FakePlayer> _legacyFakePlayers = new();
        private static readonly object _registryLock = new();
        private static FakePlayer[] _legacyFakePlayerSnapshot = Array.Empty<FakePlayer>();

        public static void Add(FakePlayer fakePlayer)
        {
            if (fakePlayer == null)
                return;

            lock (_registryLock)
            {
                FakePlayers.Add(fakePlayer);
                if (fakePlayer is not Bots.BotPlayer)
                {
                    _legacyFakePlayers.Add(fakePlayer);
                    Volatile.Write(ref _legacyFakePlayerSnapshot, _legacyFakePlayers.ToArray());
                }
            }
        }

        public static bool Remove(FakePlayer fakePlayer)
        {
            if (fakePlayer == null)
                return false;

            lock (_registryLock)
            {
                bool removed = FakePlayers.Remove(fakePlayer);
                if (removed && fakePlayer is not Bots.BotPlayer)
                {
                    _legacyFakePlayers.Remove(fakePlayer);
                    Volatile.Write(ref _legacyFakePlayerSnapshot, _legacyFakePlayers.ToArray());
                }
                return removed;
            }
        }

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
                 
                FakePlayer[] legacyFakePlayers = Volatile.Read(ref _legacyFakePlayerSnapshot);
                Parallel.ForEach(legacyFakePlayers, fakePlayer =>
                {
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
