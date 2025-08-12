using Discord;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;
using DOL.GS.PacketHandler.Client.v168;
using ECS.Debug;
using log4net;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using static DOL.GS.PacketHandler.Client.v168.PlayerPositionUpdateHandler;

namespace DOL.GS
{
    public class FakePlayerService
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private const string SERVICE_NAME = nameof(FakePlayerService);

        public static List<FakePlayer> FakePlayers = new();

        private static long lastTick = 0;
        private const long TICK_INTERVAL = 1000; // 1s
        public static void Tick()
        {
            GameLoop.CurrentServiceTick = SERVICE_NAME;
            Diagnostics.StartPerfCounter(SERVICE_NAME);

            if (lastTick + TICK_INTERVAL <= GameLoop.GameLoopTime)
            {
                 
                Parallel.ForEach(FakePlayers, fakePlayer =>
                {
                    
                    GameLoopService.PostBeforeTick(static fakePlayer =>
                    {
                        using (var measure = BTUtils.MeasurePerformance($"FakePlayerTick", 10))
                        {
                            if (!fakePlayer.IsAlive)
                            {
                                long deathTime = fakePlayer.TempProperties.GetProperty<long>("DEAD_TIME");
                                if (GameLoop.GameLoopTime - deathTime > 10000)
                                {

                                    fakePlayer.Health = fakePlayer.MaxHealth;
                                    fakePlayer.Mana = fakePlayer.MaxMana;
                                    fakePlayer.Endurance = fakePlayer.MaxEndurance;
                                    measure.Start("Functions");
                                    fakePlayer.UpdateFake();
                                    fakePlayer.OnRez();
                                    fakePlayer.StopReleaseTimer();
                                    fakePlayer.Notify(GamePlayerEvent.Revive, fakePlayer);
                                    measure.End("Functions");
                                }
                            }
                                
                            measure.Start("UpdateFake");
                            fakePlayer.UpdateFake();
                            measure.End("UpdateFake");
                        }
                    }, fakePlayer);
                });
                
                lastTick = GameLoop.GameLoopTime;
            }

            Diagnostics.StopPerfCounter(SERVICE_NAME);
        }
    }
}
