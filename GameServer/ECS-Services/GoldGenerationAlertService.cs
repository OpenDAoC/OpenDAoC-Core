using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace DOL.GS
{
    public sealed class GoldGenerationAlertService : GameServiceBase
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static long lastTick = 0;
        // private const long TICK_INTERVAL = 1800000; // 30 mins
        private const long TICK_INTERVAL = 60000; // 1min

        public static GoldGenerationAlertService Instance { get; }

        static GoldGenerationAlertService()
        {
            Instance = new();
        }

        public override void Tick()
        {
            if (lastTick + TICK_INTERVAL <= GameLoop.GameLoopTime)
            {
                Console.WriteLine($"PROCESSING PARTICIPATION AWARDS");

                List<GamePlayer> list = ClientService.Instance.GetPlayers();

                // Remove objects from one sub zone, and add them to another.
                Parallel.ForEach(list, p =>
                {
                    BTPlayer player = p as BTPlayer;
                    try
                    {

                    }
                    catch (Exception e)
                    {
                        log.Error($"ServiceFail ({ServiceName}) {player.Name}", e);
                    }
                });

                lastTick = GameLoop.GameLoopTime;
            }
        }
    }

    public class GoldGeneratingEvent
    {
        public EMoneySource Source
        {
            get;
            set;
        }
        public long Amount
        {
            get;
            set;
        }
        public long Time
        {
            get;
            set;
        }
        public object ExtraData
        {
            get;
            set;
        }
    }
    //todo move somewhere else
    public enum EMoneySource
    {
        MobKill = 1,
        PlayerKill = 2,
        ConsignmentMerchant = 3,
        TaskReward = 4,
        QuestReward = 5,
        Trade = 6,
        SellItem = 7,
        GuildBank = 8,

        GMCommand = 9,
        Participation = 10,

        Unknown = 100,

        Mail = 11,
        Exploration = 12,
        SkullReward = 13,


    }
}
