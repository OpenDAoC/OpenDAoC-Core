using System;
using System.Linq;

namespace DOL.GS.Bots
{
    /// <summary>
    /// Ticks every summoned bot on the game loop: finishes world entry after summons and region
    /// changes (a job the client does for real players), then runs its <see cref="BotBrain"/>.
    /// </summary>
    public sealed class BotService : GameServiceBase
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static BotService Instance { get; }

        static BotService()
        {
            Instance = new();
        }

        public override void Tick()
        {
            ProcessPostedActionsParallel();

            foreach (BotPlayer bot in BotManager.AllSummoned().ToList())
            {
                try
                {
                    TickBot(bot);
                }
                catch (Exception e)
                {
                    if (log.IsErrorEnabled)
                        log.Error($"Bot {bot.Name} tick failed", e);
                }
            }
        }

        private static void TickBot(BotPlayer bot)
        {
            if (bot.ObjectState != GameObject.eObjectState.Active)
            {
                // Still waiting for ClientService's first AddToWorld.
                if (!bot.PendingWorldAdd)
                    return;

                bot.PendingWorldAdd = false;
                if (!bot.AddToWorld())
                {
                    log.Warn($"Bot {bot.Name} could not enter region {bot.CurrentRegionID}; returning it to its owner.");
                    BotManager.Dismiss(bot, keepActive: true);
                    return;
                }
                bot.LastPositionUpdateZone = bot.CurrentZone;
                return;
            }

            if (!bot.JoinedOwner)
            {
                bot.JoinedOwner = true;
                BotManager.OnAddedToWorld(bot);
                return;
            }

            bot.Brain.Tick();
        }
    }
}
